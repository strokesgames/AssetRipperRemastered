using AssetRipper.ShaderDecompiler.Metal.Syntax;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// A compile-time constant value: a bool, an integer or a float.
/// </summary>
/// <param name="Scalar">The type of the value.</param>
/// <param name="Integer">The value of a bool (0 or 1) or integer; unsigned values are kept as their 32-bit value.</param>
/// <param name="Real">The value of a float.</param>
internal readonly record struct MslConstant(MslScalarType Scalar, long Integer, double Real)
{
	/// <summary>
	/// Creates a bool constant.
	/// </summary>
	public static MslConstant FromBool(bool value)
	{
		return new(MslScalarType.Bool, value ? 1 : 0, 0);
	}

	/// <summary>
	/// Whether the value is non-zero.
	/// </summary>
	public bool IsTrue => Scalar is MslScalarType.Float or MslScalarType.Half ? Real != 0 : Integer != 0;

	/// <summary>
	/// The value as an HLSL literal.
	/// </summary>
	public string ToHlsl()
	{
		return Scalar switch
		{
			MslScalarType.Bool => Integer != 0 ? "true" : "false",
			MslScalarType.UInt => $"{unchecked((uint)Integer).ToString(CultureInfo.InvariantCulture)}u",
			MslScalarType.Float or MslScalarType.Half => FormatReal(Real),
			_ => Integer.ToString(CultureInfo.InvariantCulture),
		};
	}

	private static string FormatReal(double value)
	{
		string text = value.ToString("R", CultureInfo.InvariantCulture);
		return text.Contains('.') || text.Contains('E') ? text : text + ".0";
	}
}

/// <summary>
/// Evaluates MSL expressions whose value is known when the program is translated, such as Metal function constants.
/// </summary>
/// <remarks>
/// <para>
/// Unity sets Metal function constants when it creates a pipeline. The ones in Unity's programs switch Metal-only features
/// that Direct3D does not have or does differently: variable rasterization rate (<c>has_vrr_api</c>), base vertex and instance
/// adjustment (<c>has_base_vertex_instance</c>), framebuffer fetch (<c>has_framebuffer_fetch</c>) and render target remapping
/// (<c>rp_output_remap_mask</c>, <c>rp_input_remap_mask</c>). They are evaluated as Direct3D would behave: the features are off
/// and render targets are not remapped, so the branches that use them can be removed. The level of detail query
/// (<c>has_lod_query</c>), which some Metal devices lack, is on, since Direct3D has <c>CalculateLevelOfDetail</c>.
/// </para>
/// </remarks>
internal sealed class MslConstantFolder
{
	/// <summary>
	/// The identity remapping of render targets: target i reads nibble i.
	/// </summary>
	private const long IdentityRemapMask = 0x76543210;

	private readonly Dictionary<string, MslConstant> values = new(StringComparer.Ordinal);

	/// <summary>
	/// Assumptions made for function constants the translator does not know, for the report.
	/// </summary>
	public List<string> Assumptions { get; } = [];

	/// <summary>
	/// Whether <paramref name="name"/> is a known constant.
	/// </summary>
	public bool Contains(string name)
	{
		return values.ContainsKey(name);
	}

	/// <summary>
	/// Defines a function constant with the value Direct3D behavior implies.
	/// </summary>
	public void DefineFunctionConstant(string name, MslType type)
	{
		MslConstant value = name switch
		{
			"rp_output_remap_mask" or "rp_input_remap_mask" => new MslConstant(MslScalarType.UInt, IdentityRemapMask, 0),
			// Direct3D always has the level of detail query, CalculateLevelOfDetail.
			"has_lod_query" => MslConstant.FromBool(true),
			_ => type.Scalar switch
			{
				MslScalarType.Bool => MslConstant.FromBool(false),
				MslScalarType.Float or MslScalarType.Half => new MslConstant(type.Scalar, 0, 0),
				MslScalarType.UInt => new MslConstant(MslScalarType.UInt, 0, 0),
				_ => new MslConstant(MslScalarType.Int, 0, 0),
			},
		};
		if (name is not ("rp_output_remap_mask" or "rp_input_remap_mask" or "has_vrr_api" or "has_base_vertex_instance" or "has_framebuffer_fetch" or "has_lod_query"))
		{
			Assumptions.Add($"Function constant {name} is assumed to be {value.ToHlsl()}.");
		}
		values[name] = value;
	}

	/// <summary>
	/// Defines a named constant.
	/// </summary>
	public void Define(string name, MslConstant value)
	{
		values[name] = value;
	}

	/// <summary>
	/// Evaluates <paramref name="expression"/>, or returns null when its value is not known.
	/// </summary>
	public MslConstant? TryEvaluate(MslExpression expression)
	{
		try
		{
			return Evaluate(expression);
		}
		catch (OverflowException)
		{
			return null;
		}
		catch (DivideByZeroException)
		{
			return null;
		}
	}

	private MslConstant? Evaluate(MslExpression expression)
	{
		switch (expression)
		{
			case MslLiteralExpression literal:
				return ParseLiteral(literal.Text);
			case MslIdentifierExpression identifier:
				return values.TryGetValue(identifier.Name, out MslConstant value) ? value : null;
			case MslUnaryExpression { IsPostfix: false } unary:
				{
					MslConstant? operand = Evaluate(unary.Operand);
					if (operand is not { } v)
					{
						return null;
					}
					return unary.Operator switch
					{
						"!" => MslConstant.FromBool(!v.IsTrue),
						"-" => v.Scalar is MslScalarType.Float or MslScalarType.Half ? v with { Real = -v.Real } : Normalize(v.Scalar, unchecked(-v.Integer)),
						"+" => v,
						"~" => Normalize(v.Scalar, ~v.Integer),
						_ => null,
					};
				}
			case MslBinaryExpression binary:
				{
					MslConstant? left = Evaluate(binary.Left);
					MslConstant? right = Evaluate(binary.Right);
					if (left is not { } l || right is not { } r)
					{
						// && and || are known when one side decides them.
						if (binary.Operator == "&&" && ((left is { } a && !a.IsTrue) || (right is { } b && !b.IsTrue)))
						{
							return MslConstant.FromBool(false);
						}
						if (binary.Operator == "||" && ((left is { } c && c.IsTrue) || (right is { } d && d.IsTrue)))
						{
							return MslConstant.FromBool(true);
						}
						return null;
					}
					return EvaluateBinary(binary.Operator, l, r);
				}
			case MslConditionalExpression conditional:
				{
					MslConstant? condition = Evaluate(conditional.Condition);
					return condition is { } c ? Evaluate(c.IsTrue ? conditional.WhenTrue : conditional.WhenFalse) : null;
				}
			case MslCallExpression call when call.Arguments.Count == 1 && call.FunctionName is { } name && MslTypeNames.TryParseNumeric(name, out MslType type) && type.Kind == MslTypeKind.Scalar:
				{
					MslConstant? argument = Evaluate(call.Arguments[0]);
					return argument is { } a ? Convert(a, type.Scalar) : null;
				}
			case MslCastExpression cast when MslTypeNames.TryParseNumeric(cast.Type.Name, out MslType castType) && castType.Kind == MslTypeKind.Scalar:
				{
					MslConstant? operand = Evaluate(cast.Operand);
					return operand is { } o ? Convert(o, castType.Scalar) : null;
				}
			default:
				return null;
		}
	}

	private static MslConstant? EvaluateBinary(string op, MslConstant l, MslConstant r)
	{
		bool real = l.Scalar is MslScalarType.Float or MslScalarType.Half || r.Scalar is MslScalarType.Float or MslScalarType.Half;
		MslScalarType integerType = l.Scalar == MslScalarType.UInt || r.Scalar == MslScalarType.UInt ? MslScalarType.UInt : MslScalarType.Int;
		double lr = AsReal(l);
		double rr = AsReal(r);
		switch (op)
		{
			case "&&":
				return MslConstant.FromBool(l.IsTrue && r.IsTrue);
			case "||":
				return MslConstant.FromBool(l.IsTrue || r.IsTrue);
			case "==":
				return MslConstant.FromBool(real ? lr == rr : l.Integer == r.Integer);
			case "!=":
				return MslConstant.FromBool(real ? lr != rr : l.Integer != r.Integer);
			case "<":
				return MslConstant.FromBool(real ? lr < rr : l.Integer < r.Integer);
			case ">":
				return MslConstant.FromBool(real ? lr > rr : l.Integer > r.Integer);
			case "<=":
				return MslConstant.FromBool(real ? lr <= rr : l.Integer <= r.Integer);
			case ">=":
				return MslConstant.FromBool(real ? lr >= rr : l.Integer >= r.Integer);
		}
		if (real)
		{
			return op switch
			{
				"+" => new MslConstant(MslScalarType.Float, 0, lr + rr),
				"-" => new MslConstant(MslScalarType.Float, 0, lr - rr),
				"*" => new MslConstant(MslScalarType.Float, 0, lr * rr),
				"/" => new MslConstant(MslScalarType.Float, 0, lr / rr),
				_ => null,
			};
		}
		long a = l.Integer;
		long b = r.Integer;
		return op switch
		{
			"+" => Normalize(integerType, unchecked(a + b)),
			"-" => Normalize(integerType, unchecked(a - b)),
			"*" => Normalize(integerType, unchecked(a * b)),
			"/" => b == 0 ? null : Normalize(integerType, a / b),
			"%" => b == 0 ? null : Normalize(integerType, a % b),
			"&" => Normalize(integerType, a & b),
			"|" => Normalize(integerType, a | b),
			"^" => Normalize(integerType, a ^ b),
			"<<" => Normalize(l.Scalar == MslScalarType.UInt ? MslScalarType.UInt : MslScalarType.Int, unchecked(a << (int)(b & 31))),
			">>" => l.Scalar == MslScalarType.UInt
				? Normalize(MslScalarType.UInt, unchecked((long)((uint)a >> (int)(b & 31))))
				: Normalize(MslScalarType.Int, unchecked((int)a >> (int)(b & 31))),
			_ => null,
		};
	}

	private static double AsReal(MslConstant value)
	{
		return value.Scalar is MslScalarType.Float or MslScalarType.Half ? value.Real : value.Integer;
	}

	private static MslConstant Normalize(MslScalarType scalar, long value)
	{
		return scalar switch
		{
			MslScalarType.UInt => new MslConstant(MslScalarType.UInt, unchecked((uint)value), 0),
			MslScalarType.Bool => MslConstant.FromBool(value != 0),
			_ => new MslConstant(MslScalarType.Int, unchecked((int)value), 0),
		};
	}

	private static MslConstant Convert(MslConstant value, MslScalarType target)
	{
		return target switch
		{
			MslScalarType.Bool => MslConstant.FromBool(value.IsTrue),
			MslScalarType.Float or MslScalarType.Half => new MslConstant(target, 0, AsReal(value)),
			_ => value.Scalar is MslScalarType.Float or MslScalarType.Half
				? Normalize(target, unchecked((long)Math.Truncate(value.Real)))
				: Normalize(target, value.Integer),
		};
	}

	/// <summary>
	/// Parses a literal, or returns null when it is not a number or bool.
	/// </summary>
	public static MslConstant? ParseLiteral(string text)
	{
		if (text == "true" || text == "false")
		{
			return MslConstant.FromBool(text == "true");
		}
		string digits = text;
		bool unsigned = false;
		bool isFloat = false;
		while (digits.Length > 0 && digits[^1] is 'u' or 'U' or 'l' or 'L' or 'f' or 'F' or 'h' or 'H')
		{
			char suffix = digits[^1];
			if (suffix is 'u' or 'U')
			{
				unsigned = true;
			}
			else if (suffix is 'f' or 'F' or 'h' or 'H')
			{
				if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
				{
					break;
				}
				isFloat = true;
			}
			digits = digits[..^1];
		}
		if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
		{
			if (!ulong.TryParse(digits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong hex))
			{
				return null;
			}
			return Normalize(unsigned || hex > int.MaxValue ? MslScalarType.UInt : MslScalarType.Int, unchecked((long)hex));
		}
		if (isFloat || digits.Contains('.') || digits.Contains('e') || digits.Contains('E'))
		{
			return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) ? new MslConstant(MslScalarType.Float, 0, real) : null;
		}
		if (!long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer))
		{
			return null;
		}
		return Normalize(unsigned ? MslScalarType.UInt : MslScalarType.Int, integer);
	}
}
