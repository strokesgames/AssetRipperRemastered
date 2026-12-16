using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

/// <summary>
/// Creates <see cref="SgExpression"/> nodes in a canonical form and keeps one instance per structure.
/// </summary>
/// <remarks>
/// <para>
/// Additions and multiplications are flattened and their operands sorted, constants are folded, subtraction is addition of a
/// negation, and a negated product carries its sign in its constant factor. Two computations of the same value therefore
/// usually end up as the same node, even when they come from different passes, which is what lets surface values found in
/// different passes share graph nodes.
/// </para>
/// <para>
/// Operands of commutative operations are sorted by <see cref="SgExpression.Shape"/> first, so that the lanes of a vector,
/// which differ only in their components, keep their operands in the same order.
/// </para>
/// </remarks>
internal sealed partial class SgExpressionFactory
{
	private readonly Dictionary<string, SgExpression> interned = new(StringComparer.Ordinal);
	private readonly Dictionary<SgExpression, ulong> shapeHashes = [];
	private int nextId;
	private int nextUnknown;

	/// <summary>
	/// The number of distinct nodes created.
	/// </summary>
	public int Count => interned.Count;

	/// <summary>
	/// A constant.
	/// </summary>
	public SgExpression Constant(float value)
	{
		// -0 and 0 are the same constant for the purposes of the graph.
		if (value == 0)
		{
			value = 0;
		}
		string key = $"c|{BitConverter.SingleToInt32Bits(value).ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => new SgExpression(nextId++, SgOp.Constant, [], new SgExpressionData(Value: value)));
	}

	/// <summary>
	/// A leaf that reads <paramref name="source"/>.
	/// </summary>
	public SgExpression Source(SgSource source)
	{
		string key = $"s|{source.Kind}|{source.Name}|{source.Component.ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => new SgExpression(nextId++, SgOp.Source, [], new SgExpressionData(Source: source)));
	}

	/// <summary>
	/// A value that could not be followed. Every call creates a distinct node.
	/// </summary>
	public SgExpression Unknown(string reason)
	{
		string key = $"u|{(nextUnknown++).ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => new SgExpression(nextId++, SgOp.Unknown, [], new SgExpressionData(Reason: reason)));
	}

	/// <summary>
	/// The sum of <paramref name="terms"/>.
	/// </summary>
	public SgExpression Add(params IEnumerable<SgExpression> terms)
	{
		List<SgExpression> flat = [];
		float constant = 0;
		foreach (SgExpression term in terms)
		{
			if (term.Op == SgOp.Add)
			{
				foreach (SgExpression child in term.Children)
				{
					if (child.Op == SgOp.Constant)
					{
						constant += child.Value;
					}
					else
					{
						flat.Add(child);
					}
				}
			}
			else if (term.Op == SgOp.Constant)
			{
				constant += term.Value;
			}
			else
			{
				flat.Add(term);
			}
		}
		if (constant != 0 || flat.Count == 0)
		{
			flat.Add(Constant(constant));
		}
		if (flat.Count == 1)
		{
			return flat[0];
		}
		return Node(SgOp.Add, Sort(flat));
	}

	/// <summary>
	/// <paramref name="left"/> minus <paramref name="right"/>.
	/// </summary>
	public SgExpression Subtract(SgExpression left, SgExpression right)
	{
		return Add(left, Negate(right));
	}

	/// <summary>
	/// The product of <paramref name="factors"/>.
	/// </summary>
	public SgExpression Multiply(params IEnumerable<SgExpression> factors)
	{
		List<SgExpression> flat = [];
		float constant = 1;
		Stack<SgExpression> pending = new(factors.Reverse());
		while (pending.Count > 0)
		{
			SgExpression factor = pending.Pop();
			switch (factor.Op)
			{
				case SgOp.Multiply:
					foreach (SgExpression child in factor.Children)
					{
						pending.Push(child);
					}
					break;
				case SgOp.Negate:
					constant = -constant;
					pending.Push(factor.Children[0]);
					break;
				case SgOp.Constant:
					constant *= factor.Value;
					break;
				default:
					flat.Add(factor);
					break;
			}
		}
		if (constant == 0)
		{
			return Constant(0);
		}
		if (flat.Count == 0)
		{
			return Constant(constant);
		}
		if (constant != 1 && constant != -1)
		{
			flat.Add(Constant(constant));
		}
		SgExpression product = flat.Count == 1 ? flat[0] : Node(SgOp.Multiply, Sort(flat));
		return constant == -1 ? NegateNode(product) : product;
	}

	/// <summary>
	/// The negation of <paramref name="value"/>.
	/// </summary>
	public SgExpression Negate(SgExpression value)
	{
		switch (value.Op)
		{
			case SgOp.Negate:
				return value.Children[0];
			case SgOp.Constant:
				return Constant(-value.Value);
			case SgOp.Multiply:
				return Multiply(value.Children.Append(Constant(-1)));
			default:
				return NegateNode(value);
		}
	}

	private SgExpression NegateNode(SgExpression value)
	{
		if (value.Op == SgOp.Negate)
		{
			return value.Children[0];
		}
		if (value.Op == SgOp.Multiply && value.Children.Any(c => c.Op == SgOp.Constant))
		{
			return Multiply(value.Children.Append(Constant(-1)));
		}
		return Node(SgOp.Negate, [value]);
	}

	/// <summary>
	/// <paramref name="dividend"/> divided by <paramref name="divisor"/>.
	/// </summary>
	public SgExpression Divide(SgExpression dividend, SgExpression divisor)
	{
		if (divisor.Op == SgOp.Constant && divisor.Value != 0)
		{
			return Multiply(dividend, Constant(1 / divisor.Value));
		}
		if (dividend.IsConstant(1))
		{
			return Unary(SgOp.Reciprocal, divisor);
		}
		if (divisor.Op == SgOp.SquareRoot)
		{
			return Multiply(dividend, Unary(SgOp.ReciprocalSquareRoot, divisor.Children[0]));
		}
		return Node(SgOp.Divide, [dividend, divisor]);
	}

	/// <summary>
	/// A one-operand function, folded when the operand is constant.
	/// </summary>
	public SgExpression Unary(SgOp op, SgExpression value)
	{
		if (value.Op == SgOp.Constant)
		{
			float? folded = Fold(op, value.Value);
			if (folded is { } result && float.IsFinite(result))
			{
				return Constant(result);
			}
		}
		switch (op)
		{
			case SgOp.Saturate when value.Op == SgOp.Saturate:
				return value;
			case SgOp.Absolute when value.Op == SgOp.Absolute:
				return value;
			case SgOp.Absolute when value.Op == SgOp.Negate:
				return Unary(SgOp.Absolute, value.Children[0]);
			case SgOp.Negate:
				return Negate(value);
			case SgOp.Reciprocal when value.Op == SgOp.SquareRoot:
				// 1 / length(v) is how Shader Graph renormalizes interpolated vectors; it is rsqrt(dot(v, v)).
				return Unary(SgOp.ReciprocalSquareRoot, value.Children[0]);
		}
		return Node(op, [value]);
	}

	/// <summary>
	/// The smaller (<paramref name="maximum"/> false) or larger of two values.
	/// </summary>
	public SgExpression MinMax(bool maximum, SgExpression left, SgExpression right)
	{
		if (left.Op == SgOp.Constant && right.Op == SgOp.Constant)
		{
			return Constant(maximum ? MathF.Max(left.Value, right.Value) : MathF.Min(left.Value, right.Value));
		}
		if (ReferenceEquals(left, right))
		{
			return left;
		}
		return Node(maximum ? SgOp.Maximum : SgOp.Minimum, Sort([left, right]));
	}

	/// <summary>
	/// A comparison.
	/// </summary>
	public SgExpression Compare(SgCompare relation, SgExpression left, SgExpression right, bool integer)
	{
		string key = $"cmp|{relation}|{integer}|{left.Id.ToString(CultureInfo.InvariantCulture)}|{right.Id.ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => Finish(new SgExpression(nextId++, SgOp.Compare, [left, right], new SgExpressionData(Relation: relation, IsIntegerComparison: integer))));
	}

	/// <summary>
	/// The logical negation of a boolean.
	/// </summary>
	public SgExpression Not(SgExpression value)
	{
		if (value.Op == SgOp.Not)
		{
			return value.Children[0];
		}
		if (value.Op == SgOp.Compare && !value.IsIntegerComparison)
		{
			// Only safe when the operands are not NaN, which holds for the values a surface computes.
			SgCompare inverse = value.Relation switch
			{
				SgCompare.Equal => SgCompare.NotEqual,
				SgCompare.NotEqual => SgCompare.Equal,
				SgCompare.Less => SgCompare.GreaterEqual,
				SgCompare.LessEqual => SgCompare.Greater,
				SgCompare.Greater => SgCompare.LessEqual,
				_ => SgCompare.Less,
			};
			return Compare(inverse, value.Children[0], value.Children[1], false);
		}
		return Node(SgOp.Not, [value]);
	}

	/// <summary>
	/// The logical and (<paramref name="or"/> false) or or of two booleans.
	/// </summary>
	public SgExpression Logical(bool or, SgExpression left, SgExpression right)
	{
		if (ReferenceEquals(left, right))
		{
			return left;
		}
		return Node(or ? SgOp.Or : SgOp.And, Sort([left, right]));
	}

	/// <summary>
	/// <c><paramref name="condition"/> ? <paramref name="whenTrue"/> : <paramref name="whenFalse"/></c>.
	/// </summary>
	public SgExpression Select(SgExpression condition, SgExpression whenTrue, SgExpression whenFalse)
	{
		if (ReferenceEquals(whenTrue, whenFalse))
		{
			return whenTrue;
		}
		if (condition.Op == SgOp.Not)
		{
			return Select(condition.Children[0], whenFalse, whenTrue);
		}
		return Node(SgOp.Select, [condition, whenTrue, whenFalse]);
	}

	/// <summary>
	/// One channel of a texture sample.
	/// </summary>
	/// <param name="texture">The texture and how it is sampled.</param>
	/// <param name="channel">The channel, 0 to 3.</param>
	/// <param name="arguments">The address components, then the gradients, bias or level.</param>
	public SgExpression Sample(SgTexture texture, int channel, SgExpression[] arguments)
	{
		StringBuilder key = new();
		key.Append($"t|{texture.Name}|{texture.Sampler}|{texture.Kind}|{texture.CoordinateCount.ToString(CultureInfo.InvariantCulture)}|{texture.Dimension.ToString(CultureInfo.InvariantCulture)}|{channel.ToString(CultureInfo.InvariantCulture)}");
		foreach (SgExpression argument in arguments)
		{
			key.Append('|').Append(argument.Id.ToString(CultureInfo.InvariantCulture));
		}
		return Intern(key.ToString(), () => Finish(new SgExpression(nextId++, SgOp.Sample, arguments, new SgExpressionData(Texture: texture, Channel: channel))));
	}

	/// <summary>
	/// A node like <paramref name="template"/> with new operands, built through the canonicalizing constructors.
	/// </summary>
	public SgExpression Rebuild(SgExpression template, SgExpression[] children)
	{
		return template.Op switch
		{
			SgOp.Constant or SgOp.Source or SgOp.Unknown or SgOp.IntegerConstant => template,
			SgOp.Compare when template.IsUnsignedComparison => IntegerCompare(template.Relation, children[0], children[1], true),
			_ when SgIntegerOps.IsBitOperation(template.Op) => Integer(template.Op, children),
			SgOp.Add => Add(children),
			SgOp.Multiply => Multiply(children),
			SgOp.Negate => Negate(children[0]),
			SgOp.Divide => Divide(children[0], children[1]),
			SgOp.Minimum => MinMax(false, children[0], children[1]),
			SgOp.Maximum => MinMax(true, children[0], children[1]),
			SgOp.Compare => Compare(template.Relation, children[0], children[1], template.IsIntegerComparison),
			SgOp.And => Logical(false, children[0], children[1]),
			SgOp.Or => Logical(true, children[0], children[1]),
			SgOp.Not => Not(children[0]),
			SgOp.Select => Select(children[0], children[1], children[2]),
			SgOp.Sample => Sample(template.Texture!, template.Channel, children),
			_ => Unary(template.Op, children[0]),
		};
	}

	/// <summary>
	/// Replaces the nodes of <paramref name="expression"/> for which <paramref name="replace"/> returns a value, and rebuilds the rest.
	/// </summary>
	public SgExpression Rewrite(SgExpression expression, Func<SgExpression, SgExpression?> replace, Dictionary<SgExpression, SgExpression>? cache = null)
	{
		cache ??= [];
		if (cache.TryGetValue(expression, out SgExpression? done))
		{
			return done;
		}
		// Deep expressions throw a catchable exception here instead of overflowing the stack, which would end the export.
		RuntimeHelpers.EnsureSufficientExecutionStack();
		SgExpression result;
		if (replace(expression) is { } replacement)
		{
			result = replacement;
		}
		else if (expression.Children.Length == 0)
		{
			result = expression;
		}
		else
		{
			SgExpression[] children = new SgExpression[expression.Children.Length];
			bool changed = false;
			for (int i = 0; i < children.Length; i++)
			{
				children[i] = Rewrite(expression.Children[i], replace, cache);
				changed |= !ReferenceEquals(children[i], expression.Children[i]);
			}
			result = changed ? Rebuild(expression, children) : expression;
		}
		cache[expression] = result;
		return result;
	}

	/// <summary>
	/// The lane-independent structure hash of <paramref name="expression"/>.
	/// </summary>
	public ulong GetShapeHash(SgExpression expression)
	{
		return shapeHashes[expression];
	}

	private SgExpression Node(SgOp op, SgExpression[] children)
	{
		StringBuilder key = new();
		key.Append((int)op);
		foreach (SgExpression child in children)
		{
			key.Append('|').Append(child.Id.ToString(CultureInfo.InvariantCulture));
		}
		return Intern(key.ToString(), () => Finish(new SgExpression(nextId++, op, children, default)));
	}

	private SgExpression Intern(string key, Func<SgExpression> create)
	{
		if (!interned.TryGetValue(key, out SgExpression? existing))
		{
			existing = create();
			if (!shapeHashes.ContainsKey(existing))
			{
				Finish(existing);
			}
			interned.Add(key, existing);
		}
		return existing;
	}

	private SgExpression Finish(SgExpression expression)
	{
		ulong hash = 14695981039346656037UL;
		hash = Mix(hash, (ulong)expression.Op);
		switch (expression.Op)
		{
			case SgOp.Source:
				hash = Mix(hash, (ulong)expression.Source.Kind);
				hash = Mix(hash, expression.Source.Name);
				break;
			case SgOp.Unknown:
				hash = Mix(hash, (ulong)expression.Id);
				break;
			case SgOp.Compare:
				hash = Mix(hash, (ulong)expression.Relation);
				if (expression.IsUnsignedComparison)
				{
					hash = Mix(hash, "unsigned");
				}
				break;
			case SgOp.Sample:
				hash = Mix(hash, expression.Texture!.Name);
				hash = Mix(hash, (ulong)expression.Texture.Kind);
				break;
		}
		int size = 1;
		foreach (SgExpression child in expression.Children)
		{
			hash = Mix(hash, shapeHashes[child]);
			size = size > int.MaxValue - child.Size ? int.MaxValue : size + child.Size;
		}
		shapeHashes[expression] = hash;
		expression.Shape = hash.ToString("X16", CultureInfo.InvariantCulture);
		expression.Size = size;
		return expression;
	}

	private SgExpression[] Sort(List<SgExpression> operands)
	{
		operands.Sort((a, b) =>
		{
			int byShape = shapeHashes[a].CompareTo(shapeHashes[b]);
			return byShape != 0 ? byShape : a.Id.CompareTo(b.Id);
		});
		return [.. operands];
	}

	private static ulong Mix(ulong hash, ulong value)
	{
		unchecked
		{
			for (int i = 0; i < 8; i++)
			{
				hash ^= (value >> (i * 8)) & 0xFF;
				hash *= 1099511628211UL;
			}
			return hash;
		}
	}

	private static ulong Mix(ulong hash, string value)
	{
		unchecked
		{
			foreach (char c in value)
			{
				hash ^= c;
				hash *= 1099511628211UL;
			}
			return Mix(hash, (ulong)value.Length);
		}
	}

	private static float? Fold(SgOp op, float x)
	{
		return op switch
		{
			SgOp.Negate => -x,
			SgOp.Reciprocal => 1 / x,
			SgOp.SquareRoot => MathF.Sqrt(x),
			SgOp.ReciprocalSquareRoot => 1 / MathF.Sqrt(x),
			SgOp.Saturate => Math.Clamp(x, 0, 1),
			SgOp.Absolute => MathF.Abs(x),
			SgOp.Exponent2 => MathF.Pow(2, x),
			SgOp.Logarithm2 => MathF.Log2(x),
			SgOp.Sine => MathF.Sin(x),
			SgOp.Cosine => MathF.Cos(x),
			SgOp.Fraction => x - MathF.Floor(x),
			SgOp.Floor => MathF.Floor(x),
			SgOp.Ceiling => MathF.Ceiling(x),
			SgOp.Round => MathF.Round(x, MidpointRounding.ToEven),
			SgOp.Truncate => MathF.Truncate(x),
			SgOp.DdX or SgOp.DdY => 0,
			_ => null,
		};
	}
}
