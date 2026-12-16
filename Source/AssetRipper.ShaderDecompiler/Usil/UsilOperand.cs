using AssetRipper.ShaderDecompiler.Hlsl;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// One operand of a <see cref="UsilInstruction"/>: a register, an immediate or a named shader parameter.
/// </summary>
internal sealed class UsilOperand
{
	/// <summary>
	/// Creates an operand with no type.
	/// </summary>
	public UsilOperand()
	{
	}

	/// <summary>
	/// Creates a deep copy of <paramref name="original"/>.
	/// </summary>
	public UsilOperand(UsilOperand original)
	{
		OperandType = original.OperandType;
		ImmInt = original.ImmInt;
		ImmFloat = original.ImmFloat;
		AbsoluteValue = original.AbsoluteValue;
		Negative = original.Negative;
		TransposeMatrix = original.TransposeMatrix;
		RegisterIndex = original.RegisterIndex;
		ArrayIndex = original.ArrayIndex;
		ArrayRelative = original.ArrayRelative is null ? null : new UsilOperand(original.ArrayRelative);
		ArrayRelativeDivisor = original.ArrayRelativeDivisor;
		MetadataName = original.MetadataName;
		MetadataNameAssigned = original.MetadataNameAssigned;
		MetadataNameWithArray = original.MetadataNameWithArray;
		Comment = original.Comment;
		Children = new UsilOperand[original.Children.Length];
		for (int i = 0; i < original.Children.Length; i++)
		{
			Children[i] = new UsilOperand(original.Children[i]);
		}
		Mask = [.. original.Mask];
		DisplayMask = original.DisplayMask;
		ValueKind = original.ValueKind;
		IntegerStorage = original.IntegerStorage;
		LaneStorage = original.LaneStorage is null ? null : [.. original.LaneStorage];
		InlinedDefinition = original.InlinedDefinition;
		InlineExpression = original.InlineExpression;
		Variable = original.Variable;
	}

	/// <summary>
	/// Creates a scalar integer immediate.
	/// </summary>
	public UsilOperand(int value)
	{
		OperandType = UsilOperandType.ImmediateInt;
		ImmInt = [value];
		Mask = [0];
		ValueKind = UsilValueKind.Int;
	}

	/// <summary>
	/// Creates a scalar float immediate.
	/// </summary>
	public UsilOperand(float value)
	{
		OperandType = UsilOperandType.ImmediateFloat;
		ImmFloat = [value];
		Mask = [0];
	}

	/// <summary>
	/// What the operand refers to.
	/// </summary>
	public UsilOperandType OperandType { get; set; } = UsilOperandType.None;

	/// <summary>
	/// The lanes of an integer immediate. Bit patterns are kept exactly.
	/// </summary>
	public int[] ImmInt { get; set; } = [];

	/// <summary>
	/// The lanes of a float immediate. Bit patterns are kept exactly.
	/// </summary>
	public float[] ImmFloat { get; set; } = [];

	/// <summary>
	/// Whether the absolute value is used.
	/// </summary>
	public bool AbsoluteValue { get; set; }

	/// <summary>
	/// Whether the value is negated.
	/// </summary>
	public bool Negative { get; set; }

	/// <summary>
	/// Whether matrix elements are addressed column-major.
	/// </summary>
	public bool TransposeMatrix { get; set; }

	/// <summary>
	/// The register number.
	/// </summary>
	public int RegisterIndex { get; set; }

	/// <summary>
	/// The constant part of the array index.
	/// </summary>
	public int ArrayIndex { get; set; }

	/// <summary>
	/// The dynamic part of the array index, or null.
	/// </summary>
	public UsilOperand? ArrayRelative { get; set; }

	/// <summary>
	/// The divisor applied to <see cref="ArrayRelative"/>, used when a register index becomes a matrix array element index.
	/// </summary>
	public int ArrayRelativeDivisor { get; set; } = 1;

	/// <summary>
	/// The resolved parameter name, or null.
	/// </summary>
	public string? MetadataName { get; set; }

	/// <summary>
	/// Whether <see cref="MetadataName"/> replaces the register name.
	/// </summary>
	public bool MetadataNameAssigned { get; set; }

	/// <summary>
	/// Whether the array index is still written after <see cref="MetadataName"/>.
	/// </summary>
	public bool MetadataNameWithArray { get; set; }

	/// <summary>
	/// The text of a comment operand.
	/// </summary>
	public string Comment { get; set; } = string.Empty;

	/// <summary>
	/// The parts of a <see cref="UsilOperandType.Multiple"/> operand.
	/// </summary>
	public UsilOperand[] Children { get; set; } = [];

	/// <summary>
	/// The selected components.
	/// </summary>
	public int[] Mask { get; set; } = [];

	/// <summary>
	/// Whether the component selection is written.
	/// </summary>
	public bool DisplayMask { get; set; } = true;

	/// <summary>
	/// The type the operand's storage holds: float for registers, the declared type for constant buffer parameters.
	/// </summary>
	public UsilValueKind ValueKind { get; set; } = UsilValueKind.Float;

	/// <summary>
	/// Whether the register is kept in its <c>uint</c> variable (the register name with an <c>i</c> prefix).
	/// </summary>
	public bool IntegerStorage { get; set; }

	/// <summary>
	/// The storage of each selected component when some are kept as <c>uint</c> and some as float, otherwise null.
	/// </summary>
	public UsilValueKind[]? LaneStorage { get; set; }

	/// <summary>
	/// The instruction whose value this read takes as an inline expression, see <see cref="UsilInstruction.IsInlined"/>, or null.
	/// </summary>
	public UsilInstruction? InlinedDefinition { get; set; }

	/// <summary>
	/// The HLSL of <see cref="InlinedDefinition"/>, set by the HLSL writer on the copy of the operand it writes, or null.
	/// </summary>
	public HlslInlineExpression? InlineExpression { get; set; }

	/// <summary>
	/// The readable variable or member a register operand is written as, or null for the register name.
	/// </summary>
	/// <remarks>
	/// Set only while the HLSL writer writes a function (see <c>HlslProgramNaming</c>); the register, mask and storage stay
	/// as they are, so only the text changes.
	/// </remarks>
	public UsilVariableName? Variable { get; set; }

	/// <summary>
	/// Whether the operand is an immediate.
	/// </summary>
	public bool IsImmediate => OperandType is UsilOperandType.ImmediateInt or UsilOperandType.ImmediateFloat;

	/// <summary>
	/// The number of components the operand produces.
	/// </summary>
	public int GetValueCount()
	{
		switch (OperandType)
		{
			case UsilOperandType.ImmediateFloat:
				return ImmFloat.Length;
			case UsilOperandType.ImmediateInt:
				return ImmInt.Length;
			case UsilOperandType.Multiple:
				int sum = 0;
				foreach (UsilOperand operand in Children)
				{
					sum += operand.GetValueCount();
				}
				return sum;
			default:
				return Mask.Length;
		}
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return ToString(false);
	}

	/// <summary>
	/// Writes the operand as HLSL.
	/// </summary>
	/// <param name="forceHideMask">Omits the component selection.</param>
	public string ToString(bool forceHideMask)
	{
		return ToString(forceHideMask, true);
	}

	/// <summary>
	/// Writes the operand as HLSL.
	/// </summary>
	/// <param name="forceHideMask">Omits the component selection.</param>
	/// <param name="includeModifiers">Writes the negation and absolute value; when false the caller applies them after a type conversion.</param>
	public string ToString(bool forceHideMask, bool includeModifiers)
	{
		if (Variable is not null && !MetadataNameAssigned)
		{
			return ToVariableString(forceHideMask, includeModifiers);
		}
		string prefix = string.Empty;
		string body = string.Empty;
		string suffix = string.Empty;
		bool displayMask = DisplayMask && !forceHideMask;
		bool absolute = includeModifiers && AbsoluteValue;

		if (!MetadataNameAssigned)
		{
			prefix = IntegerStorage ? $"i{GetTypeShortForm(OperandType)}" : GetTypeShortForm(OperandType);
		}
		if (absolute)
		{
			prefix = $"abs({prefix}";
		}
		if (includeModifiers && Negative)
		{
			prefix = $"-{prefix}";
		}

		if (MetadataNameAssigned)
		{
			body = MetadataName ?? string.Empty;
		}
		else
		{
			switch (OperandType)
			{
				case UsilOperandType.None:
					body = "none";
					break;
				case UsilOperandType.Null:
					body = "null";
					break;
				case UsilOperandType.Comment:
					body = Comment;
					break;
				case UsilOperandType.TempRegister:
				case UsilOperandType.InputRegister:
				case UsilOperandType.OutputRegister:
				case UsilOperandType.ResourceRegister:
				case UsilOperandType.SamplerRegister:
				case UsilOperandType.Sampler2D:
				case UsilOperandType.Sampler3D:
				case UsilOperandType.SamplerCube:
				case UsilOperandType.ConstantBuffer:
				case UsilOperandType.Matrix:
				case UsilOperandType.IndexableTempRegister:
				case UsilOperandType.InputControlPointRegister:
				case UsilOperandType.OutputControlPointRegister:
					body = RegisterIndex.ToString(CultureInfo.InvariantCulture);
					break;
				case UsilOperandType.ImmediateConstantBuffer:
				case UsilOperandType.PatchConstantRegister:
					body = string.Empty;
					break;
				case UsilOperandType.ImmediateInt:
					body = ImmInt.Length == 1
						? FormatInt(ImmInt[0])
						: $"int{ImmInt.Length}({string.Join(", ", ImmInt.Select(FormatInt))})";
					break;
				case UsilOperandType.ImmediateFloat:
					body = ImmFloat.Length == 1
						? FormatFloat(ImmFloat[0])
						: $"float{ImmFloat.Length}({string.Join(", ", ImmFloat.Select(FormatFloat))})";
					break;
				case UsilOperandType.Multiple:
					body = $"float{GetValueCount()}({string.Join(", ", Children.Select(c => c.ToString()))})";
					break;
				default:
					if (HlslNamingUtils.HasSpecialInputOutputName(OperandType))
					{
						body = HlslNamingUtils.GetSpecialInputOutputName(OperandType);
					}
					break;
			}
		}

		if (!MetadataNameAssigned || MetadataNameWithArray)
		{
			switch (OperandType)
			{
				case UsilOperandType.ConstantBuffer:
				case UsilOperandType.Matrix:
				case UsilOperandType.IndexableTempRegister:
				case UsilOperandType.ImmediateConstantBuffer:
				case UsilOperandType.InputControlPointRegister:
				case UsilOperandType.OutputControlPointRegister:
				case UsilOperandType.PatchConstantRegister:
					body += $"[{FormatArrayIndex()}]";
					break;
			}
		}

		if (OperandType != UsilOperandType.ImmediateFloat &&
			OperandType != UsilOperandType.ImmediateInt &&
			OperandType != UsilOperandType.Multiple &&
			(!HlslNamingUtils.HasSpecialInputOutputName(OperandType) || HlslNamingUtils.HasComponentSelection(OperandType)) &&
			displayMask)
		{
			StringBuilder maskBuilder = new();
			if (Mask.Length > 0)
			{
				maskBuilder.Append('.');
			}

			if (OperandType == UsilOperandType.Matrix)
			{
				string[] names = TransposeMatrix ? UsilConstants.TransposedMatrixMaskChars : UsilConstants.MatrixMaskChars;
				foreach (int component in Mask)
				{
					int element = (ArrayIndex * 4) + component;
					if (component < 0 || component > 3 || element < 0 || element >= names.Length)
					{
						throw new InvalidOperationException($"Matrix element {ArrayIndex}.{component} of {body} is out of range.");
					}
					maskBuilder.Append(names[element]);
				}
			}
			else
			{
				foreach (int component in Mask)
				{
					if (component < 0 || component > 3)
					{
						throw new InvalidOperationException($"Component index {component} of {body} is out of range.");
					}
					maskBuilder.Append(UsilConstants.MaskChars[component]);
				}
			}

			suffix = maskBuilder.ToString();
			if (suffix == ".xyzw")
			{
				suffix = string.Empty;
			}
		}

		if (absolute)
		{
			suffix = $"{suffix})";
		}

		return $"{prefix}{body}{suffix}";
	}

	/// <summary>
	/// Writes a register operand as the variable or member of <see cref="Variable"/>, with the selected components mapped
	/// to the variable's own.
	/// </summary>
	private string ToVariableString(bool forceHideMask, bool includeModifiers)
	{
		UsilVariableName variable = Variable!;
		string text = IntegerStorage ? variable.IntegerName : variable.FloatName;
		if (DisplayMask && !forceHideMask)
		{
			text += variable.GetSwizzle(Mask);
		}
		if (includeModifiers && AbsoluteValue)
		{
			text = $"abs({text})";
		}
		if (includeModifiers && Negative)
		{
			text = $"-{text}";
		}
		return text;
	}

	/// <summary>
	/// Writes the operand as an integer array index.
	/// </summary>
	/// <remarks>
	/// Relative indices hold unsigned integer bits; a register is float storage, so its bits are reinterpreted with <c>asuint</c>.
	/// Unsigned arithmetic also keeps divisions of the index cheap shifts, as in the original program.
	/// </remarks>
	public string ToIndexString()
	{
		if (OperandType == UsilOperandType.ImmediateInt && ImmInt.Length > 0)
		{
			return FormatInt(ImmInt[0]);
		}
		if (OperandType == UsilOperandType.ImmediateFloat && ImmFloat.Length > 0)
		{
			return FormatInt(BitConverter.SingleToInt32Bits(ImmFloat[0]));
		}
		string text = ToString();
		return ValueKind switch
		{
			UsilValueKind.Float or UsilValueKind.Int => $"asuint({text})",
			UsilValueKind.Bool => $"uint({text})",
			_ => text,
		};
	}

	private string FormatArrayIndex()
	{
		if (ArrayRelative is null)
		{
			return ArrayIndex.ToString(CultureInfo.InvariantCulture);
		}

		string relative = ArrayRelativeDivisor == 1 ? ArrayRelative.ToIndexString() : $"{ArrayRelative.ToIndexString()} / {ArrayRelativeDivisor}";
		return ArrayIndex == 0 ? relative : $"{relative} + {ArrayIndex.ToString(CultureInfo.InvariantCulture)}";
	}

	/// <summary>
	/// Writes an integer immediate. Large bit patterns are written in hexadecimal.
	/// </summary>
	public static string FormatInt(int value)
	{
		if (value is >= -65536 and <= 65536)
		{
			return value.ToString(CultureInfo.InvariantCulture);
		}
		return $"0x{unchecked((uint)value):X8}";
	}

	/// <summary>
	/// Writes a float immediate so that it reads back as exactly the same value.
	/// </summary>
	/// <remarks>
	/// Values that have no HLSL literal (infinities, NaN and denormals that would flush) are written as <c>asfloat</c> of their bits.
	/// </remarks>
	public static string FormatFloat(float value)
	{
		if (!float.IsFinite(value) || float.IsSubnormal(value))
		{
			// Small integers stored in float registers are denormals; they read better as decimal bits.
			uint bits = unchecked((uint)BitConverter.SingleToInt32Bits(value));
			return bits <= 65536
				? $"asfloat({bits.ToString(CultureInfo.InvariantCulture)}u)"
				: $"asfloat(0x{bits:X8}u)";
		}
		string text = value.ToString("R", CultureInfo.InvariantCulture);
		if (text.Contains('E', StringComparison.Ordinal))
		{
			return text;
		}
		return text.Contains('.', StringComparison.Ordinal) ? text : $"{text}.0";
	}

	/// <summary>
	/// The register prefix of an operand type, such as "tmp" for temporaries.
	/// </summary>
	public static string GetTypeShortForm(UsilOperandType operandType)
	{
		return operandType switch
		{
			UsilOperandType.TempRegister => "tmp",
			UsilOperandType.IndexableTempRegister => "xtmp",
			UsilOperandType.InputRegister => "in",
			UsilOperandType.OutputRegister => "out",
			UsilOperandType.ResourceRegister => "rsc",
			UsilOperandType.UavRegister => "uav",
			UsilOperandType.SamplerRegister => "smp",
			UsilOperandType.ConstantBuffer => "cb",
			UsilOperandType.ImmediateConstantBuffer => "icb",
			UsilOperandType.InputControlPointRegister => "icp",
			UsilOperandType.OutputControlPointRegister => "ocp",
			UsilOperandType.PatchConstantRegister => "pc",
			UsilOperandType.InputDomainPoint => "vDomain",
			_ => string.Empty,
		};
	}
}
