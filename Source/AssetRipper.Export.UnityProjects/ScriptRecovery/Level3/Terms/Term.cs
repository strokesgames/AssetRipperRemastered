using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// A value computed by a method: a number of bits, a memory state or a structure.
/// </summary>
/// <remarks>
/// <para>
/// Terms are created only by a <see cref="TermFactory"/>, which returns the same object for the same term and brings every term into
/// a normal form. Two terms of one factory that are the same object have the same value for all inputs. Two different objects may
/// still have the same value; the checker then rejects a correct body, which is safe.
/// </para>
/// <para>
/// A term is immutable and never leaves the thread that recovers its method.
/// </para>
/// </remarks>
internal sealed class Term
{
	/// <summary>
	/// The depth is a number of nine bits. The limits of the engine are far below that.
	/// </summary>
	private const int MaximumDepth = 511;

	private const int ReferenceFlag = 1 << 6;
	private const int ContentsMask = ReferenceFlag - 1;
	private const int DepthShift = 7;

	private const int MaximumTextLength = 400;
	private const int MaximumTextDepth = 8;

	// A game has more terms than anything else, so the small numbers share eight bytes. A linear term has factors in place of a tag.
	private readonly object? tagOrFactors;
	private readonly byte kind;
	private readonly byte width;
	private readonly ushort depthAndContents;

	/// <inheritdoc cref="TermKind"/>
	public TermKind Kind => (TermKind)kind;

	/// <summary>
	/// The number of bits, from 1 to <see cref="TermFactory.MaximumWidth"/>, or 0 for a memory state or a structure.
	/// </summary>
	public int Width => width;

	/// <summary>
	/// The number that belongs to the operation. <see cref="TermKind"/> says what it means.
	/// </summary>
	public UInt128 Value { get; }

	/// <summary>
	/// The type, member, string or runtime value that belongs to the operation. <see cref="TermKind"/> says what it is.
	/// </summary>
	public object? Tag => Kind is TermKind.Linear ? null : tagOrFactors;

	/// <summary>
	/// The operands.
	/// </summary>
	public ImmutableArray<Term> Arguments { get; }

	/// <summary>
	/// The factor of each argument of a <see cref="TermKind.Linear"/> term, or an empty array.
	/// </summary>
	public ImmutableArray<UInt128> Factors => Kind is TermKind.Linear ? ImmutableCollectionsMarshal.AsImmutableArray((UInt128[])tagOrFactors!) : [];

	/// <summary>
	/// The number of the term in its factory, starting at 1. Operands of commutative operations are sorted by it.
	/// </summary>
	public int Id { get; }

	/// <summary>
	/// The number of operations on the longest path to a leaf.
	/// </summary>
	public int Depth => depthAndContents >> DepthShift;

	/// <inheritdoc cref="TermContents"/>
	public TermContents Contents => (TermContents)(depthAndContents & ContentsMask);

	/// <summary>
	/// The type of a value that has one: an argument, symbol, result, load, structure or structure member. Null for operations,
	/// constants and handles.
	/// </summary>
	public ManagedType? Type => Kind switch
	{
		TermKind.Argument or TermKind.Symbol or TermKind.Result or TermKind.Load or TermKind.Aggregate or TermKind.Member => Tag as ManagedType,
		_ => null,
	};

	/// <summary>
	/// Whether the term is a <see cref="TermKind.Constant"/>.
	/// </summary>
	public bool IsConstant => Kind is TermKind.Constant;

	/// <summary>
	/// Whether the term is a constant with every bit clear, which is also the null reference.
	/// </summary>
	public bool IsZero => IsConstant && Value == UInt128.Zero;

	/// <summary>
	/// Whether the value is a reference to an object, a string or a location, or a handle of the runtime. Null alone is not one.
	/// </summary>
	public bool IsReference => (depthAndContents & ReferenceFlag) != 0;

	internal Term(TermKind kind, int width, UInt128 value, object? tag, ImmutableArray<Term> arguments, ImmutableArray<UInt128> factors, int id)
	{
		this.kind = (byte)kind;
		this.width = (byte)width;
		Value = value;
		tagOrFactors = kind is TermKind.Linear ? ImmutableCollectionsMarshal.AsArray(factors) : tag;
		Arguments = arguments;
		Id = id;
		int depth = 0;
		TermContents contents = TermContents.None;
		bool isReference = kind switch
		{
			TermKind.StringLiteral or TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle
				or TermKind.VariableAddress or TermKind.FieldAddress or TermKind.ElementAddress or TermKind.BoxedValueAddress => true,
			TermKind.IfThenElse => arguments[1].IsReference || arguments[2].IsReference,
			_ => Type is { IsReference: true },
		};
		foreach (Term argument in arguments)
		{
			depth = int.Max(depth, argument.Depth + 1);
			contents |= argument.Contents;
			if (argument.IsReference && IsArithmetic(kind))
			{
				contents |= TermContents.ReferenceArithmetic;
			}
		}
		if (kind is TermKind.Equal or TermKind.IfThenElse && MixesReferenceAndNumber(arguments[^2], arguments[^1]))
		{
			contents |= TermContents.ReferenceArithmetic;
		}
		contents |= kind switch
		{
			TermKind.Undefined => TermContents.Undefined,
			TermKind.StackPointer => TermContents.StackAddress,
			TermKind.Runtime => TermContents.RuntimeValue,
			TermKind.Symbol => TermContents.Symbol,
			TermKind.Load => TermContents.Load,
			_ => TermContents.None,
		};
		depthAndContents = (ushort)((int.Min(depth, MaximumDepth) << DepthShift) | (isReference ? ReferenceFlag : 0) | (int)contents);
	}

	/// <summary>
	/// Whether any of the given contents occur in the term.
	/// </summary>
	public bool Contains(TermContents contents)
	{
		return (Contents & contents) != 0;
	}

	/// <summary>
	/// The number of the term, which is the only thing that tells it apart in its factory. Terms are only the same if they are the same
	/// object.
	/// </summary>
	public override int GetHashCode()
	{
		return Id;
	}

	/// <summary>
	/// Whether a reference must not be an operand of an operation. Comparing references with each other or with null and choosing
	/// between them is fine.
	/// </summary>
	private static bool IsArithmetic(TermKind kind)
	{
		return kind is (>= TermKind.Linear and <= TermKind.Not)
			or TermKind.LessUnsigned or TermKind.LessSigned
			or (>= TermKind.FloatAdd and <= TermKind.ConvertFloat);
	}

	/// <summary>
	/// Whether one of two values is a reference and the other one a number that is not null.
	/// </summary>
	private static bool MixesReferenceAndNumber(Term a, Term b)
	{
		return (a.IsReference && b.IsConstant && !b.IsZero) || (b.IsReference && a.IsConstant && !a.IsZero);
	}

	/// <summary>
	/// A short text for messages and test failures. It is the same on every run.
	/// </summary>
	public override string ToString()
	{
		StringBuilder builder = new();
		Write(builder, 0);
		return builder.ToString();
	}

	private void Write(StringBuilder builder, int depth)
	{
		if (depth > MaximumTextDepth || builder.Length > MaximumTextLength)
		{
			builder.Append("...");
			return;
		}
		switch (Kind)
		{
			case TermKind.Constant:
				AppendNumber(builder, Value, Width);
				builder.Append(CultureInfo.InvariantCulture, $":{Width}");
				return;
			case TermKind.Argument:
				builder.Append(CultureInfo.InvariantCulture, $"arg{Value}");
				return;
			case TermKind.Symbol or TermKind.Result or TermKind.Memory:
				string name = Kind switch
				{
					TermKind.Symbol => "symbol",
					TermKind.Result => "result",
					_ => "memory",
				};
				builder.Append(CultureInfo.InvariantCulture, $"{name}{Value >> 32}.{Value & uint.MaxValue}");
				return;
			case TermKind.StringLiteral:
				builder.Append(CultureInfo.InvariantCulture, $"\"{Tag}\"");
				return;
			case TermKind.Linear:
				WriteLinear(builder, depth);
				return;
			default:
				WriteOperation(builder, depth);
				return;
		}
	}

	private void WriteLinear(StringBuilder builder, int depth)
	{
		builder.Append('(');
		for (int i = 0; i < Arguments.Length; i++)
		{
			if (i > 0)
			{
				builder.Append(" + ");
			}
			if (Factors[i] != UInt128.One)
			{
				AppendNumber(builder, Factors[i], Width);
				builder.Append('*');
			}
			Arguments[i].Write(builder, depth + 1);
		}
		if (Value != UInt128.Zero)
		{
			builder.Append(" + ");
			AppendNumber(builder, Value, Width);
		}
		builder.Append(')');
	}

	private void WriteOperation(StringBuilder builder, int depth)
	{
		builder.Append(CultureInfo.InvariantCulture, $"{Kind}");
		if (Width > 1)
		{
			builder.Append(CultureInfo.InvariantCulture, $":{Width}");
		}
		if (Tag is not null)
		{
			builder.Append(CultureInfo.InvariantCulture, $"<{Tag}>");
		}
		bool hasValue = Kind is TermKind.VariableAddress or TermKind.Undefined or TermKind.Extract or TermKind.Member or TermKind.FloatRound or TermKind.FloatFunction
			|| (Kind is TermKind.And && Value != TermFactory.Mask(Width))
			|| (Kind is TermKind.Or or TermKind.Xor && Value != UInt128.Zero);
		if (hasValue)
		{
			builder.Append('[');
			AppendNumber(builder, Value, 0);
			builder.Append(']');
		}
		if (Arguments.IsEmpty)
		{
			return;
		}
		builder.Append('(');
		for (int i = 0; i < Arguments.Length; i++)
		{
			if (i > 0)
			{
				builder.Append(", ");
			}
			Arguments[i].Write(builder, depth + 1);
		}
		builder.Append(')');
	}

	/// <summary>
	/// Writes small numbers in decimal, small negative numbers with a sign and everything else in hexadecimal.
	/// </summary>
	private static void AppendNumber(StringBuilder builder, UInt128 value, int width)
	{
		UInt128 small = 0x10000;
		if (value < small)
		{
			builder.Append(CultureInfo.InvariantCulture, $"{value}");
			return;
		}
		UInt128 negated = unchecked(UInt128.Zero - value) & TermFactory.Mask(width);
		if (width > 0 && negated < small)
		{
			builder.Append(CultureInfo.InvariantCulture, $"-{negated}");
			return;
		}
		builder.Append(CultureInfo.InvariantCulture, $"0x{value:x}");
	}
}
