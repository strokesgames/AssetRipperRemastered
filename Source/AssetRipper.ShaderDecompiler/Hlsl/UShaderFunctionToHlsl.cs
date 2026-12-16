using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes a <see cref="UShaderProgram"/> as an HLSL entry function.
/// </summary>
/// <remarks>
/// <para>
/// Registers stay untyped float4 variables: <c>tmpN</c> for temporaries, <c>inN</c> and <c>outN</c> for the input and output
/// registers, which <see cref="HlslFunctionInterface"/> fills from and copies to the structs. Every instruction reads its
/// operands as the type it works on and writes its result back as float bits, using <c>asint</c>, <c>asuint</c> and
/// <c>asfloat</c>. Those are free reinterpretations, so integer and bitwise values keep their exact bits and the compiler
/// produces the same instructions as for the original source.
/// </para>
/// <para>
/// Comparisons produce the all-ones or zero masks DXBC uses, and conditions test the bits for zero.
/// Instructions without a writer are emitted as comments and listed in <see cref="UnhandledInstructions"/>.
/// </para>
/// </remarks>
internal sealed partial class UShaderFunctionToHlsl
{
	private const string TrueMask = "0xFFFFFFFFu";

	private readonly UShaderProgram program;
	private readonly HlslFunctionInterface functionInterface;
	private readonly StringBuilder stringBuilder = new();
	private readonly string baseIndent;
	private int indentLevel;
	private int scratchCount;
	private int switchDepth;

	/// <summary>
	/// Creates a writer for <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The program.</param>
	/// <param name="functionInterface">The function declaration and the signature mapping.</param>
	/// <param name="indentDepth">The number of tabs every line starts with.</param>
	public UShaderFunctionToHlsl(UShaderProgram shader, HlslFunctionInterface functionInterface, int indentDepth)
	{
		program = shader;
		this.functionInterface = functionInterface;
		baseIndent = new string('\t', indentDepth);
	}

	/// <summary>
	/// The instructions that had no HLSL writer, as USIL text.
	/// </summary>
	public List<string> UnhandledInstructions { get; } = [];

	/// <summary>
	/// Writes the entry function.
	/// </summary>
	public string WriteFunction()
	{
		return WriteFunctionWithInlining();
	}

	private string WriteFunctionBody()
	{
		stringBuilder.Clear();
		UnhandledInstructions.Clear();
		switchDepth = 0;

		AppendLine(functionInterface.Declaration);
		AppendLine("{");
		indentLevel++;
		if (!IsVoid && functionInterface.ReturnType.Length > 0)
		{
			// Outputs written to the members directly need the members zeroed, as the output registers were.
			string result = functionInterface.ReturnType;
			AppendLine(functionInterface.Naming?.InitializeResult == true ? $"{result} o = ({result})0;" : $"{result} o;");
		}
		foreach (string line in functionInterface.Prologue)
		{
			AppendLine(line);
		}
		WriteLocals();
		foreach (UsilInstruction instruction in program.Instructions)
		{
			WriteInstructionWithInlining(instruction);
		}
		indentLevel = 0;
		AppendLine("}");

		return stringBuilder.ToString();
	}

	private void WriteLocals()
	{
		if (functionInterface.Naming is { } naming)
		{
			WriteNamedLocals(naming.GetLocals(inliningEnabled));
			return;
		}
		foreach (UsilLocal local in program.Locals)
		{
			WriteLocal(local);
		}
	}

	/// <summary>
	/// Writes the locals of a function with readable names, declaring consecutive variables of one type in one statement,
	/// as in <c>float4 tmp0, tmp1;</c>.
	/// </summary>
	/// <remarks>
	/// The variables keep the order of their declarations, which the compiler's register allocation follows (see
	/// <see cref="Naming.HlslProgramNaming"/>); a long list continues in another statement.
	/// </remarks>
	private void WriteNamedLocals(IReadOnlyList<UsilLocal> locals)
	{
		const int MaximumLength = 100;
		StringBuilder line = new();
		string? type = null;
		foreach (UsilLocal local in locals)
		{
			if (local.IsArray)
			{
				FlushDeclaration(line);
				type = null;
				WriteLocal(local);
				continue;
			}
			if (type is not null && (!string.Equals(type, local.Type, StringComparison.Ordinal) || line.Length + local.Name.Length + 2 > MaximumLength))
			{
				FlushDeclaration(line);
				type = null;
			}
			if (type is null)
			{
				type = local.Type;
				line.Append(local.Type).Append(' ').Append(local.Name);
			}
			else
			{
				line.Append(", ").Append(local.Name);
			}
		}
		FlushDeclaration(line);
	}

	private void FlushDeclaration(StringBuilder line)
	{
		if (line.Length > 0)
		{
			AppendLine($"{line};");
			line.Clear();
		}
	}

	private void WriteLocal(UsilLocal local)
	{
		if (local.IsArray && local.DefaultValues.Count > 0)
		{
			// Constant data becomes an immediate constant buffer, as it was in the original program.
			AppendLine($"static const {local.Type} {local.Name}[{local.DefaultValues.Count}] =");
			AppendLine("{");
			indentLevel++;
			UsilValueKind kind = local.Type.StartsWith("uint", StringComparison.Ordinal) ? UsilValueKind.UInt : UsilValueKind.Float;
			for (int i = 0; i < local.DefaultValues.Count; i++)
			{
				string comma = i != local.DefaultValues.Count - 1 ? "," : string.Empty;
				AppendLine($"{Literal(local.DefaultValues[i], kind, true)}{comma}");
			}
			indentLevel--;
			AppendLine("};");
		}
		else if (local.IsArray)
		{
			AppendLine($"{local.Type} {local.Name}[{local.ArrayLength}];");
		}
		else
		{
			AppendLine($"{local.Type} {local.Name};");
		}
	}

	private void WriteInstruction(UsilInstruction inst)
	{
		if (inst.InstructionType is UsilInstructionType.Move or UsilInstructionType.MoveConditional && inst.DestOperand?.LaneStorage is not null
			&& UsilInstructionKinds.GetDestinationKind(inst) is null && TrySplitCopy(inst))
		{
			return;
		}
		List<UsilOperand> s = inst.SrcOperands;
		UsilValueKind arithmetic = ArithmeticKind(inst);
		switch (inst.InstructionType)
		{
			case UsilInstructionType.Move:
				{
					UsilValueKind kind = UsilInstructionKinds.GetDestinationKind(inst) ?? DestinationKind(inst);
					Assign(inst, WrapSaturate(inst, Read(s[0], kind, true)), kind);
				}
				break;
			case UsilInstructionType.MoveConditional:
				{
					UsilValueKind kind = UsilInstructionKinds.GetDestinationKind(inst) ?? DestinationKind(inst);
					Assign(inst, WrapSaturate(inst, $"{Condition(s[0], true)} ? {Read(s[1], kind, true)} : {Read(s[2], kind, true)}"), kind);
				}
				break;
			case UsilInstructionType.Add:
				Assign(inst, WrapSaturate(inst, $"{ReadLeftOfSum(s[0], arithmetic)} + {Read(s[1], arithmetic, true)}"), arithmetic);
				break;
			case UsilInstructionType.Subtract:
				Assign(inst, WrapSaturate(inst, $"{ReadLeftOfSum(s[0], arithmetic)} - {Parenthesize(Read(s[1], arithmetic, true))}"), arithmetic);
				break;
			case UsilInstructionType.Multiply:
				Assign(inst, WrapSaturate(inst, $"{Parenthesize(Read(s[0], arithmetic, true))} * {Parenthesize(Read(s[1], arithmetic, true))}"), arithmetic);
				break;
			case UsilInstructionType.Divide:
				Assign(inst, WrapSaturate(inst, $"{Parenthesize(Read(s[0], arithmetic, true))} / {Parenthesize(Read(s[1], arithmetic, true))}"), arithmetic);
				break;
			case UsilInstructionType.Remainder:
				Assign(inst, $"{Parenthesize(Read(s[0], UsilValueKind.UInt, true))} % {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", UsilValueKind.UInt);
				break;
			case UsilInstructionType.MultiplyAdd:
				Assign(inst, WrapSaturate(inst, $"{Parenthesize(Read(s[0], arithmetic, true))} * {Parenthesize(Read(s[1], arithmetic, true))}{Addend(s[2], arithmetic)}"), arithmetic);
				break;
			case UsilInstructionType.And:
				if (TryWriteMaskSelect(inst))
				{
					break;
				}
				Assign(inst, $"{Parenthesize(Read(s[0], UsilValueKind.UInt, true))} & {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", UsilValueKind.UInt);
				break;
			case UsilInstructionType.Or:
				Assign(inst, $"{Parenthesize(Read(s[0], UsilValueKind.UInt, true))} | {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", UsilValueKind.UInt);
				break;
			case UsilInstructionType.Xor:
				Assign(inst, $"{Parenthesize(Read(s[0], UsilValueKind.UInt, true))} ^ {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", UsilValueKind.UInt);
				break;
			case UsilInstructionType.Not:
				Assign(inst, $"~{Parenthesize(Read(s[0], UsilValueKind.UInt, true))}", UsilValueKind.UInt);
				break;
			case UsilInstructionType.Minimum:
				Assign(inst, WrapSaturate(inst, $"min({Read(s[0], arithmetic, true)}, {Read(s[1], arithmetic, true)})"), arithmetic);
				break;
			case UsilInstructionType.Maximum:
				Assign(inst, WrapSaturate(inst, $"max({Read(s[0], arithmetic, true)}, {Read(s[1], arithmetic, true)})"), arithmetic);
				break;
			case UsilInstructionType.SquareRoot:
				FloatFunction(inst, "sqrt");
				break;
			case UsilInstructionType.SquareRootReciprocal:
				FloatFunction(inst, "rsqrt");
				break;
			case UsilInstructionType.Logarithm2:
				FloatFunction(inst, "log2");
				break;
			case UsilInstructionType.Exponent2:
				FloatFunction(inst, "exp2");
				break;
			case UsilInstructionType.ToThePower:
				Assign(inst, WrapSaturate(inst, $"pow({Read(s[0], UsilValueKind.Float)}, {Read(s[1], UsilValueKind.Float)})"), UsilValueKind.Float);
				break;
			case UsilInstructionType.Reciprocal:
				FloatFunction(inst, "rcp");
				break;
			case UsilInstructionType.Fractional:
				FloatFunction(inst, "frac");
				break;
			case UsilInstructionType.Floor:
				FloatFunction(inst, "floor");
				break;
			case UsilInstructionType.Ceiling:
				FloatFunction(inst, "ceil");
				break;
			case UsilInstructionType.Round:
				FloatFunction(inst, "round");
				break;
			case UsilInstructionType.Truncate:
				FloatFunction(inst, "trunc");
				break;
			case UsilInstructionType.Sine:
				FloatFunction(inst, "sin");
				break;
			case UsilInstructionType.Cosine:
				FloatFunction(inst, "cos");
				break;
			case UsilInstructionType.DerivativeRenderTargetX:
				FloatFunction(inst, "ddx");
				break;
			case UsilInstructionType.DerivativeRenderTargetY:
				FloatFunction(inst, "ddy");
				break;
			case UsilInstructionType.DerivativeRenderTargetXCoarse:
				FloatFunction(inst, "ddx_coarse");
				break;
			case UsilInstructionType.DerivativeRenderTargetYCoarse:
				FloatFunction(inst, "ddy_coarse");
				break;
			case UsilInstructionType.DerivativeRenderTargetXFine:
				FloatFunction(inst, "ddx_fine");
				break;
			case UsilInstructionType.DerivativeRenderTargetYFine:
				FloatFunction(inst, "ddy_fine");
				break;
			case UsilInstructionType.IntToFloat:
				Assign(inst, $"float{Size(s[0])}({Read(s[0], UsilValueKind.Int)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.UIntToFloat:
				Assign(inst, $"float{Size(s[0])}({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.FloatToInt:
				Assign(inst, $"int{Size(s[0])}({Read(s[0], UsilValueKind.Float)})", UsilValueKind.Int);
				break;
			case UsilInstructionType.FloatToUInt:
				Assign(inst, $"uint{Size(s[0])}({Read(s[0], UsilValueKind.Float)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.ShiftLeft:
				Assign(inst, $"{Parenthesize(Read(s[0], arithmetic, true))} << {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", arithmetic);
				break;
			case UsilInstructionType.ShiftRight:
				Assign(inst, $"{Parenthesize(Read(s[0], arithmetic, true))} >> {Parenthesize(Read(s[1], UsilValueKind.UInt, true))}", arithmetic);
				break;
			case UsilInstructionType.BitFieldExtractUnsigned:
				{
					string width = Read(s[0], UsilValueKind.UInt);
					Assign(inst, $"({Parenthesize(Read(s[2], UsilValueKind.UInt))} >> {Parenthesize(Read(s[1], UsilValueKind.UInt))}) & ((1u << {Parenthesize(width)}) - 1u)", UsilValueKind.UInt);
				}
				break;
			case UsilInstructionType.BitFieldExtractSigned:
				{
					string width = Read(s[0], UsilValueKind.Int);
					string offset = Read(s[1], UsilValueKind.Int);
					Assign(inst, $"({Parenthesize(Read(s[2], UsilValueKind.Int))} << (32 - {Parenthesize(width)} - {Parenthesize(offset)})) >> (32 - {Parenthesize(width)})", UsilValueKind.Int);
				}
				break;
			case UsilInstructionType.BitFieldInsert:
				{
					string mask = $"(((1u << {Parenthesize(Read(s[0], UsilValueKind.UInt))}) - 1u) << {Parenthesize(Read(s[1], UsilValueKind.UInt))})";
					Assign(inst, $"(({Parenthesize(Read(s[2], UsilValueKind.UInt))} << {Parenthesize(Read(s[1], UsilValueKind.UInt))}) & {mask}) | ({Parenthesize(Read(s[3], UsilValueKind.UInt))} & ~{mask})", UsilValueKind.UInt);
				}
				break;
			case UsilInstructionType.BitReverse:
				Assign(inst, $"reversebits({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.CountBits:
				Assign(inst, $"countbits({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.FirstBitLow:
				Assign(inst, $"firstbitlow({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.FirstBitHigh:
				Assign(inst, $"firstbithigh({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.FirstBitHighSigned:
				Assign(inst, $"firstbithigh({Read(s[0], UsilValueKind.Int)})", UsilValueKind.Int);
				break;
			case UsilInstructionType.FirstBitHighFromMsb:
				{
					// firstbithigh counts from the least significant bit; -1 (no bit) stays -1.
					string bit = $"firstbithigh({Read(s[0], UsilValueKind.UInt)})";
					Assign(inst, $"{bit} == 0xFFFFFFFFu ? 0xFFFFFFFFu : 31u - {bit}", UsilValueKind.UInt);
				}
				break;
			case UsilInstructionType.FirstBitHighSignedFromMsb:
				{
					string bit = $"firstbithigh({Read(s[0], UsilValueKind.Int)})";
					Assign(inst, $"{bit} == -1 ? -1 : 31 - {bit}", UsilValueKind.Int);
				}
				break;
			case UsilInstructionType.HalfToFloat:
				Assign(inst, $"f16tof32({Read(s[0], UsilValueKind.UInt)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.FloatToHalf:
				Assign(inst, $"f32tof16({Read(s[0], UsilValueKind.Float)})", UsilValueKind.UInt);
				break;
			case UsilInstructionType.DotProduct2:
			case UsilInstructionType.DotProduct3:
			case UsilInstructionType.DotProduct4:
				Assign(inst, WrapSaturate(inst, $"dot({Read(s[0], UsilValueKind.Float)}, {Read(s[1], UsilValueKind.Float)})"), UsilValueKind.Float);
				break;
			case UsilInstructionType.Equal:
				Compare(inst, "==");
				break;
			case UsilInstructionType.NotEqual:
				Compare(inst, "!=");
				break;
			case UsilInstructionType.LessThan:
				Compare(inst, "<");
				break;
			case UsilInstructionType.LessThanOrEqual:
				Compare(inst, "<=");
				break;
			case UsilInstructionType.GreaterThan:
				Compare(inst, ">");
				break;
			case UsilInstructionType.GreaterThanOrEqual:
				Compare(inst, ">=");
				break;
			case UsilInstructionType.Sample:
				WriteSample(inst, "Sample", 0);
				break;
			case UsilInstructionType.SampleLODBias:
				WriteSample(inst, "SampleBias", 1);
				break;
			case UsilInstructionType.SampleLOD:
				WriteSample(inst, "SampleLevel", 1);
				break;
			case UsilInstructionType.SampleComparison:
				WriteSample(inst, "SampleCmp", 1);
				break;
			case UsilInstructionType.SampleComparisonLODZero:
				WriteSample(inst, "SampleCmpLevelZero", 1);
				break;
			case UsilInstructionType.SampleDerivative:
				WriteSample(inst, "SampleGrad", 2);
				break;
			case UsilInstructionType.Gather:
				WriteGather(inst, false);
				break;
			case UsilInstructionType.GatherComparison:
				WriteGather(inst, true);
				break;
			case UsilInstructionType.LevelOfDetail:
				WriteLevelOfDetail(inst);
				break;
			case UsilInstructionType.LoadResource:
			case UsilInstructionType.LoadResourceMultisampled:
				WriteLoad(inst);
				break;
			case UsilInstructionType.LoadResourceRaw:
				WriteLoadRaw(inst);
				break;
			case UsilInstructionType.LoadResourceStructured:
				WriteLoadStructured(inst);
				break;
			case UsilInstructionType.LoadUavTyped:
				Assign(inst, $"{ResourceName(s[1])}[{Read(s[0], UsilValueKind.UInt)}]{ResultSwizzle(s[1])}", ResourceKind(s[1]));
				break;
			case UsilInstructionType.StoreUavTyped:
				AppendLine($"{CommentString(inst)}{ResourceName(s[0])}[{Read(s[1], UsilValueKind.UInt)}] = {Read(s[2], ResourceKind(s[0]))};");
				break;
			case UsilInstructionType.ResourceDimensionInfo:
				WriteResourceDimensionInfo(inst);
				break;
			case UsilInstructionType.SampleCountInfo:
				WriteSampleCountInfo(inst);
				break;
			case UsilInstructionType.SamplePosition:
				WriteSamplePosition(inst);
				break;
			case UsilInstructionType.EvaluateAttributeCentroid:
				Assign(inst, $"EvaluateAttributeCentroid({Read(s[0], UsilValueKind.Float)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.EvaluateAttributeAtSample:
				Assign(inst, $"EvaluateAttributeAtSample({Read(s[0], UsilValueKind.Float)}, {Read(s[1], UsilValueKind.UInt)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.EvaluateAttributeSnapped:
				Assign(inst, $"EvaluateAttributeSnapped({Read(s[0], UsilValueKind.Float)}, {Read(s[1], UsilValueKind.Int)})", UsilValueKind.Float);
				break;
			case UsilInstructionType.Discard:
				AppendLine($"{CommentString(inst)}discard;");
				break;
			case UsilInstructionType.IfTrue:
				AppendLine($"{CommentString(inst)}{IfAttribute(inst)}if ({Condition(s[0], true)}) {{");
				indentLevel++;
				break;
			case UsilInstructionType.IfFalse:
				AppendLine($"{CommentString(inst)}{IfAttribute(inst)}if ({Condition(s[0], false)}) {{");
				indentLevel++;
				break;
			case UsilInstructionType.Else:
				indentLevel--;
				AppendLine($"{CommentString(inst)}}} else {{");
				indentLevel++;
				break;
			case UsilInstructionType.EndIf:
			case UsilInstructionType.EndLoop:
			case UsilInstructionType.EndSwitch:
				if (inst.InstructionType == UsilInstructionType.EndSwitch && switchDepth > 0)
				{
					switchDepth--;
				}
				indentLevel--;
				AppendLine($"{CommentString(inst)}}}");
				break;
			case UsilInstructionType.Loop:
				AppendLine($"{CommentString(inst)}{GetBlockAttribute(inst)}while (true) {{");
				indentLevel++;
				break;
			case UsilInstructionType.Break:
				AppendLine($"{CommentString(inst)}break;");
				break;
			case UsilInstructionType.Continue:
				AppendLine($"{CommentString(inst)}continue;");
				break;
			case UsilInstructionType.Switch:
				AppendLine($"{CommentString(inst)}switch ({Read(s[0], UsilValueKind.Int)}) {{");
				indentLevel++;
				switchDepth++;
				break;
			case UsilInstructionType.Case:
				AppendLine($"{CommentString(inst)}case {Read(s[0], UsilValueKind.Int)}:");
				break;
			case UsilInstructionType.Default:
				AppendLine($"{CommentString(inst)}default:");
				break;
			case UsilInstructionType.Return:
				foreach (string line in functionInterface.Epilogue)
				{
					AppendLine(line);
				}
				AppendLine($"{CommentString(inst)}{(IsVoid ? "return;" : functionInterface.ReturnStatement)}");
				break;
			case UsilInstructionType.EmitVertex:
			case UsilInstructionType.CutPrimitive:
			case UsilInstructionType.EmitVertexThenCut:
				WriteStreamInstruction(inst);
				break;
			case UsilInstructionType.Comment:
				AppendLine($"//{inst.DestOperand?.Comment}");
				break;
			case UsilInstructionType.Intrinsic when inst.Intrinsic is not null:
				WriteIntrinsic(inst, inst.Intrinsic);
				break;
			case UsilInstructionType.UavAtomic when inst.Intrinsic is not null:
				WriteUavAtomic(inst, inst.Intrinsic);
				break;
			default:
				if (WriteMemoryInstruction(inst))
				{
					break;
				}
				UnhandledInstructions.Add(inst.ToString());
				AppendLine($"// ERROR: no HLSL for this instruction: {inst}");
				break;
		}
	}

	/// <summary>
	/// The type an arithmetic instruction computes in, from its integer flags.
	/// </summary>
	private static UsilValueKind ArithmeticKind(UsilInstruction inst)
	{
		return UsilInstructionKinds.GetArithmeticKind(inst);
	}

	private static UsilValueKind DestinationKind(UsilInstruction inst)
	{
		return inst.DestOperand?.ValueKind ?? UsilValueKind.Float;
	}

	private void FloatFunction(UsilInstruction inst, string function)
	{
		Assign(inst, WrapSaturate(inst, $"{function}({Read(inst.SrcOperands[0], UsilValueKind.Float)})"), UsilValueKind.Float);
	}

	private void Compare(UsilInstruction inst, string comparison)
	{
		UsilValueKind kind = ArithmeticKind(inst);
		string test = $"{Read(inst.SrcOperands[0], kind, true)} {comparison} {Read(inst.SrcOperands[1], kind, true)}";
		Assign(inst, $"({test}) ? {TrueMask} : 0u", UsilValueKind.UInt);
	}

	/// <summary>
	/// A boolean test of an operand's bits, as DXBC conditions test registers for zero.
	/// </summary>
	private string Condition(UsilOperand operand, bool nonZero)
	{
		if (ReadInlineTest(operand, nonZero) is { } test)
		{
			return test;
		}
		string bits = Read(operand, UsilValueKind.UInt);
		return nonZero ? $"{Parenthesize(bits)} != 0u" : $"{Parenthesize(bits)} == 0u";
	}

	private void WriteSample(UsilInstruction inst, string method, int extraCount)
	{
		// Source order: address, resource, sampler, extras (bias, level, reference or the two gradients), then the sampler type.
		List<UsilOperand> s = inst.SrcOperands;
		List<string> arguments = [SamplerName(s[2]), Read(s[0], UsilValueKind.Float)];
		for (int i = 0; i < extraCount; i++)
		{
			arguments.Add(Read(s[3 + i], UsilValueKind.Float));
		}
		AddOffset(inst, arguments, FindResource(s[1])?.OffsetCount ?? 2);
		string sample = $"{ResourceName(s[1])}.{method}({string.Join(", ", arguments)})";
		if (inst.ConvertsNormalMapToRgb)
		{
			sample = $"{NormalMapUnpacking.FunctionName}({sample})";
		}
		Assign(inst, $"{sample}{ResultSwizzle(s[1])}", ResourceKind(s[1]));
	}

	private void WriteGather(UsilInstruction inst, bool comparison)
	{
		// Source order: address, resource, sampler, [reference], channel.
		List<UsilOperand> s = inst.SrcOperands;
		List<string> arguments = [SamplerName(s[2]), Read(s[0], UsilValueKind.Float)];
		int channelIndex = 3;
		if (comparison)
		{
			arguments.Add(Read(s[3], UsilValueKind.Float));
			channelIndex = 4;
		}
		int channel = channelIndex < s.Count && s[channelIndex].ImmInt.Length > 0 ? s[channelIndex].ImmInt[0] : 0;
		AddOffset(inst, arguments, 2);
		string method = (comparison ? "GatherCmp" : "Gather") + channel switch
		{
			1 => "Green",
			2 => "Blue",
			3 => "Alpha",
			_ => string.Empty,
		};
		Assign(inst, $"{ResourceName(s[1])}.{method}({string.Join(", ", arguments)}){ResultSwizzle(s[1])}", ResourceKind(s[1]));
	}

	private void WriteLevelOfDetail(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		string texture = ResourceName(s[1]);
		string arguments = $"{SamplerName(s[2])}, {Read(s[0], UsilValueKind.Float)}";
		string value = $"float4({texture}.CalculateLevelOfDetail({arguments}), {texture}.CalculateLevelOfDetailUnclamped({arguments}), 0.0, 0.0)";
		Assign(inst, $"{value}{ResultSwizzle(s[1], true)}", UsilValueKind.Float);
	}

	private void WriteLoad(UsilInstruction inst)
	{
		// Source order: address, resource, [sample index].
		List<UsilOperand> s = inst.SrcOperands;
		List<string> arguments = [Read(s[0], UsilValueKind.Int)];
		if (inst.InstructionType == UsilInstructionType.LoadResourceMultisampled)
		{
			arguments.Add(s.Count > 2 ? Read(s[2], UsilValueKind.Int) : "0");
		}
		UsilResource? resource = FindResource(s[1]);
		if (resource is null || !resource.IsBuffer)
		{
			AddOffset(inst, arguments, resource?.OffsetCount ?? 2);
		}
		Assign(inst, $"{ResourceName(s[1])}.Load({string.Join(", ", arguments)}){ResultSwizzle(s[1])}", ResourceKind(s[1]));
	}

	private void WriteResourceDimensionInfo(UsilInstruction inst)
	{
		// Source order: resource (its mask selects width, height, depth or elements, and levels per destination lane), mip level, return type.
		List<UsilOperand> s = inst.SrcOperands;
		if (inst.DestOperand is null || inst.DestOperand.OperandType == UsilOperandType.Null)
		{
			return;
		}
		UsilResource? resource = FindResource(s[0]);
		int returnType = s.Count > 2 && s[2].ImmInt.Length > 0 ? s[2].ImmInt[0] : 0;
		bool unsigned = returnType == 2;
		string scratch = $"resinfo{scratchCount++}";
		string type = unsigned ? "uint" : "float";
		int sizes = resource?.SizeComponentCount ?? 2;
		bool hasLevels = resource is null || (!resource.IsMultisampled && !resource.IsBuffer && !resource.IsWritable);

		List<string> arguments = [];
		if (hasLevels)
		{
			arguments.Add(Read(s[1], UsilValueKind.UInt));
		}
		for (int i = 0; i < sizes; i++)
		{
			arguments.Add($"{scratch}.{UsilConstants.MaskChars[i]}");
		}
		if (hasLevels || resource?.IsMultisampled == true)
		{
			arguments.Add($"{scratch}.w");
		}
		DeclareScratch(string.Empty, $"{type}4", scratch, "0");
		AppendLine($"{ResourceName(s[0])}.GetDimensions({string.Join(", ", arguments)});");

		string value = $"{scratch}{ResultSwizzle(s[0], true)}";
		if (returnType == 1)
		{
			// resinfo_rcpFloat returns the reciprocal of the sizes, but not of the level count.
			int[] components = s[0].Mask;
			List<string> parts = [];
			foreach (int component in components)
			{
				string lane = $"{scratch}.{UsilConstants.MaskChars[component & 3]}";
				parts.Add(component < 3 ? $"rcp({lane})" : lane);
			}
			value = parts.Count == 1 ? parts[0] : $"float{parts.Count}({string.Join(", ", parts)})";
		}
		Assign(inst, value, unsigned ? UsilValueKind.UInt : UsilValueKind.Float);
	}

	private void WriteSampleCountInfo(UsilInstruction inst)
	{
		List<UsilOperand> s = inst.SrcOperands;
		string count;
		if (s.Count > 0 && s[0].OperandType == UsilOperandType.ResourceRegister)
		{
			string scratch = $"sampleinfo{scratchCount++}";
			// A multisampled array also returns its element count, so the sample count is the fourth value.
			if (FindResource(s[0])?.Type == UsilResourceType.Texture2DMSArray)
			{
				DeclareScratch(string.Empty, "uint4", scratch, "0");
				AppendLine($"{ResourceName(s[0])}.GetDimensions({scratch}.x, {scratch}.y, {scratch}.z, {scratch}.w);");
				count = $"{scratch}.w";
			}
			else
			{
				DeclareScratch(string.Empty, "uint3", scratch, "0");
				AppendLine($"{ResourceName(s[0])}.GetDimensions({scratch}.x, {scratch}.y, {scratch}.z);");
				count = $"{scratch}.z";
			}
		}
		else
		{
			count = "GetRenderTargetSampleCount()";
		}
		Assign(inst, inst.IsIntUnsigned ? count : $"float({count})", inst.IsIntUnsigned ? UsilValueKind.UInt : UsilValueKind.Float);
	}

	private void WriteIntrinsic(UsilInstruction inst, UsilIntrinsic intrinsic)
	{
		List<UsilOperand> s = inst.SrcOperands;
		int first = intrinsic.IsResourceMethod ? 1 : 0;
		List<string> arguments = [];
		for (int i = first; i < s.Count; i++)
		{
			arguments.Add(i == first && intrinsic.ReadsInputAttribute ? InputAttribute(s[i])
				: intrinsic.GetWideArgument(i) is not UsilWideKind.None and UsilWideKind wide ? WideArgument(s[i], wide)
				: Argument(s[i], IntrinsicArgumentKind(intrinsic, i)));
		}
		string call = intrinsic.Template is { } template
			? string.Format(CultureInfo.InvariantCulture, template, [.. arguments])
			: intrinsic.IsResourceMethod
				? $"{ResourceName(s[0])}.{intrinsic.Name}({string.Join(", ", arguments)})"
				: $"{intrinsic.Name}({string.Join(", ", arguments)})";
		if (intrinsic.ResultKind is not { } resultKind || inst.DestOperand is null || inst.DestOperand.OperandType == UsilOperandType.Null)
		{
			AppendLine($"{CommentString(inst)}{call};");
			return;
		}
		if (intrinsic.WideResult != UsilWideKind.None)
		{
			// The words of the result go through a uint2, which the destination's storage then receives like any value.
			string words = $"words{scratchCount++}";
			if (intrinsic.WideResult == UsilWideKind.Double)
			{
				AppendLine($"{CommentString(inst)}uint2 {words};");
				AppendLine($"{CommentString(inst)}asuint({call}, {words}.x, {words}.y);");
			}
			else
			{
				DeclareScratch(CommentString(inst), "uint64_t", $"{words}Value", $"(uint64_t)({call})");
				DeclareScratch(CommentString(inst), "uint2", words, $"uint2((uint){words}Value, (uint)({words}Value >> 32))");
			}
			Assign(inst, inst.DestOperand.Mask.Length == 2 ? words : $"{words}.x", UsilValueKind.UInt);
			return;
		}
		if (intrinsic.ResultComponents > 1)
		{
			// Component i of the result belongs in the destination lane that names component i.
			call += $".{string.Concat(inst.DestOperand.Mask.Select(c => UsilConstants.MaskChars[c & 3]))}";
		}
		if (resultKind == UsilValueKind.Bool)
		{
			Assign(inst, $"({call}) ? {TrueMask} : 0u", UsilValueKind.UInt);
		}
		else
		{
			Assign(inst, call, resultKind);
		}
	}

	private static UsilValueKind IntrinsicArgumentKind(UsilIntrinsic intrinsic, int index)
	{
		return index < intrinsic.ArgumentKinds.Count ? intrinsic.ArgumentKinds[index] : UsilValueKind.Float;
	}

	/// <summary>
	/// Reads a 64-bit argument from its low and high word: a double, or an unsigned or signed 64-bit integer.
	/// </summary>
	private static string WideArgument(UsilOperand operand, UsilWideKind kind)
	{
		string low;
		string high;
		if (operand.GetValueCount() < 2)
		{
			low = Read(operand, UsilValueKind.UInt);
			high = "0u";
		}
		else if (operand.OperandType == UsilOperandType.ImmediateInt && !operand.Negative && !operand.AbsoluteValue)
		{
			ulong bits = unchecked(((ulong)(uint)operand.ImmInt[1] << 32) | (uint)operand.ImmInt[0]);
			double value = BitConverter.Int64BitsToDouble(unchecked((long)bits));
			if (kind == UsilWideKind.Double && double.IsFinite(value))
			{
				// A constant is written as a double literal when it has one, such as 0.5L.
				string text = value.ToString("R", CultureInfo.InvariantCulture);
				return text.Contains('.', StringComparison.Ordinal) || text.Contains('E', StringComparison.Ordinal) ? $"{text}L" : $"{text}.0L";
			}
			if (kind != UsilWideKind.Double)
			{
				// A 64-bit integer constant is written as one literal, such as 0x5851F42D4C957F2Dull.
				return kind == UsilWideKind.Int64 ? $"(int64_t)0x{bits:X16}ull" : $"0x{bits:X16}ull";
			}
			low = $"0x{unchecked((uint)bits):X8}u";
			high = $"0x{unchecked((uint)(bits >> 32)):X8}u";
		}
		else
		{
			low = Read(SelectLanes(operand, [0]), UsilValueKind.UInt);
			high = Read(SelectLanes(operand, [1]), UsilValueKind.UInt);
		}
		string combined = $"((uint64_t)({high}) << 32 | (uint64_t)({low}))";
		return kind switch
		{
			UsilWideKind.Double => $"asdouble({low}, {high})",
			UsilWideKind.Int64 => $"(int64_t){combined}",
			_ => combined,
		};
	}

	/// <summary>
	/// Reads an intrinsic argument; a bool argument tests the bits for zero.
	/// </summary>
	private static string Argument(UsilOperand operand, UsilValueKind kind)
	{
		return kind == UsilValueKind.Bool ? $"{Parenthesize(Read(operand, UsilValueKind.UInt))} != 0u" : Read(operand, kind);
	}

	/// <summary>
	/// The input attribute an input register operand was copied from, such as <c>i.texcoord1.x</c>, for the functions
	/// that evaluate an attribute at another position.
	/// </summary>
	private string InputAttribute(UsilOperand operand)
	{
		if (operand.OperandType == UsilOperandType.InputRegister && functionInterface.InputAttributes is { } attributes && operand.Mask.Length > 0)
		{
			List<(string Expression, int Component, int Width)> lanes = [];
			foreach (int component in operand.Mask)
			{
				if (!attributes.TryGetValue((operand.RegisterIndex, component), out (string Expression, int Component, int Width) lane))
				{
					lanes.Clear();
					break;
				}
				lanes.Add(lane);
			}
			if (lanes.Count > 0 && lanes.All(l => string.Equals(l.Expression, lanes[0].Expression, StringComparison.Ordinal)))
			{
				bool whole = lanes[0].Width == lanes.Count && lanes.Select((l, i) => l.Component == i).All(b => b);
				return whole ? lanes[0].Expression : $"{lanes[0].Expression}.{string.Concat(lanes.Select(l => UsilConstants.MaskChars[l.Component & 3]))}";
			}
		}
		return Read(operand, UsilValueKind.Float);
	}

	private void WriteUavAtomic(UsilInstruction inst, UsilIntrinsic intrinsic)
	{
		// Source order: view, address, then the values (the comparison value first for a compare and exchange).
		List<UsilOperand> s = inst.SrcOperands;
		UsilResource? view = program.Uavs.GetValueOrDefault(s[0].RegisterIndex);
		string name = ResourceName(s[0]);
		List<string> values = [];
		for (int i = 2; i < s.Count; i++)
		{
			values.Add(Read(s[i], IntrinsicArgumentKind(intrinsic, i - 2)));
		}
		bool hasResult = intrinsic.ResultKind is not null && inst.DestOperand is { OperandType: not UsilOperandType.Null };
		UsilValueKind resultKind = intrinsic.ResultKind ?? UsilValueKind.UInt;
		string target = view?.Type switch
		{
			UsilResourceType.ByteAddressBuffer => string.Empty,
			UsilResourceType.StructuredBuffer => $"{name}[{Read(SelectLanes(s[1], [0]), UsilValueKind.UInt)}].data[{StructuredDword(s[1])}]",
			_ => $"{name}[{Read(s[1], UsilValueKind.UInt)}]",
		};
		bool signed = values.Count > 0 && IntrinsicArgumentKind(intrinsic, 0) == UsilValueKind.Int;
		if (view?.Type == UsilResourceType.StructuredBuffer && signed && intrinsic.Name is "InterlockedMin" or "InterlockedMax")
		{
			WriteSignedStructuredMinMax(inst, intrinsic, target, values[0], hasResult);
			return;
		}
		string? scratch = hasResult ? $"atomic{scratchCount++}" : null;
		if (scratch is not null)
		{
			AppendLine($"{CommentString(inst)}{TypeName(resultKind)} {scratch};");
			values.Add(scratch);
		}
		AppendLine(view?.Type == UsilResourceType.ByteAddressBuffer
			? $"{CommentString(inst)}{name}.{intrinsic.Name}({Read(SelectLanes(s[1], [0]), UsilValueKind.UInt)}, {string.Join(", ", values)});"
			: $"{CommentString(inst)}{intrinsic.Name}({target}, {string.Join(", ", values)});");
		if (scratch is not null)
		{
			Assign(inst, scratch, resultKind);
		}
	}

	/// <summary>
	/// The dword of a structured element that a byte offset in lane 1 of <paramref name="address"/> selects.
	/// </summary>
	private static string StructuredDword(UsilOperand address)
	{
		if (address.GetValueCount() < 2)
		{
			return "0";
		}
		UsilOperand offset = SelectLanes(address, [1]);
		return offset.IsImmediate
			? (ImmediateBits(offset, 0) / 4).ToString(CultureInfo.InvariantCulture)
			: $"{Parenthesize(Read(offset, UsilValueKind.UInt))} >> 2";
	}

	/// <summary>
	/// A signed minimum or maximum on a structured buffer, whose elements are declared as uint: with a uint destination,
	/// InterlockedMin and InterlockedMax compare unsigned, so the signed comparison is written as a compare-exchange loop.
	/// </summary>
	private void WriteSignedStructuredMinMax(UsilInstruction inst, UsilIntrinsic intrinsic, string target, string value, bool hasResult)
	{
		string previous = $"atomic{scratchCount++}";
		string original = $"atomic{scratchCount++}";
		string function = intrinsic.Name == "InterlockedMin" ? "min" : "max";
		string comment = CommentString(inst);
		DeclareScratch(comment, "uint", previous, target);
		AppendLine($"{comment}[allow_uav_condition] while (true) {{");
		indentLevel++;
		AppendLine($"{comment}uint {original};");
		AppendLine($"{comment}InterlockedCompareExchange({target}, {previous}, asuint({function}(asint({previous}), {value})), {original});");
		AppendLine($"{comment}if ({original} == {previous}) {{");
		indentLevel++;
		AppendLine($"{comment}break;");
		indentLevel--;
		AppendLine($"{comment}}}");
		AppendLine($"{comment}{previous} = {original};");
		indentLevel--;
		AppendLine($"{comment}}}");
		if (hasResult)
		{
			Assign(inst, $"asint({previous})", UsilValueKind.Int);
		}
	}

	/// <summary>
	/// The attribute that makes the compiler keep the original form of an <c>if</c>: a conditional jump, a branch, or a
	/// condition whose body writes memory (see <see cref="GetBlockAttribute"/>).
	/// </summary>
	private string IfAttribute(UsilInstruction inst)
	{
		return inst.IsConditionalJump ? "[flatten] " : inst.IsBranch ? "[branch] " : GetBlockAttribute(inst);
	}

	private void WriteSamplePosition(UsilInstruction inst)
	{
		// The position is a float2; lanes past it read zero, as samplepos returns (x, y, 0, 0).
		List<UsilOperand> s = inst.SrcOperands;
		string index = Read(s[1], UsilValueKind.UInt);
		string position = s[0].OperandType == UsilOperandType.ResourceRegister
			? $"{ResourceName(s[0])}.GetSamplePosition({index})"
			: $"GetRenderTargetSamplePosition({index})";
		string swizzle = ResultSwizzle(s[0]);
		string value = s[0].Mask.All(c => c is 0 or 1)
			? $"{position}{(swizzle is ".xy" ? string.Empty : swizzle)}"
			: $"float4({position}, 0.0, 0.0){swizzle}";
		Assign(inst, value, UsilValueKind.Float);
	}

	private static void AddOffset(UsilInstruction inst, List<string> arguments, int count)
	{
		if (inst.TexelOffset is not { } offset || offset.All(o => o == 0))
		{
			return;
		}
		count = Math.Clamp(count, 1, 3);
		IEnumerable<string> lanes = offset.Take(count).Select(o => o.ToString(CultureInfo.InvariantCulture));
		arguments.Add(count == 1 ? offset[0].ToString(CultureInfo.InvariantCulture) : $"int{count}({string.Join(", ", lanes)})");
	}

	private UsilResource? FindResource(UsilOperand resource)
	{
		return resource.OperandType == UsilOperandType.UavRegister
			? program.Uavs.GetValueOrDefault(resource.RegisterIndex)
			: program.Resources.GetValueOrDefault(resource.RegisterIndex);
	}

	private static UsilValueKind ResourceKind(UsilOperand resource)
	{
		return resource.ValueKind;
	}

	private static string ResourceName(UsilOperand resource)
	{
		return resource.MetadataNameAssigned && resource.MetadataName is not null ? resource.MetadataName : resource.ToString(true);
	}

	private static string SamplerName(UsilOperand sampler)
	{
		return sampler.MetadataNameAssigned && sampler.MetadataName is not null ? sampler.MetadataName : sampler.ToString(true);
	}

	/// <summary>
	/// The swizzle that moves the returned texel components into the destination lanes.
	/// </summary>
	/// <param name="resource">The resource operand, whose mask holds one texel component per destination lane.</param>
	/// <param name="keepFull">Writes .xyzw instead of nothing for an identity swizzle.</param>
	private static string ResultSwizzle(UsilOperand resource, bool keepFull = false)
	{
		if (resource.Mask.Length == 0)
		{
			return string.Empty;
		}
		StringBuilder builder = new(".");
		foreach (int component in resource.Mask)
		{
			if (component is < 0 or > 3)
			{
				return string.Empty;
			}
			builder.Append(UsilConstants.MaskChars[component]);
		}
		string swizzle = builder.ToString();
		return swizzle == ".xyzw" && !keepFull ? string.Empty : swizzle;
	}

	/// <summary>
	/// Reads an operand as <paramref name="kind"/>, reinterpreting the bits of its storage where the types differ.
	/// </summary>
	/// <param name="operand">The operand.</param>
	/// <param name="kind">The type to read it as.</param>
	/// <param name="allowScalar">Writes an immediate with equal lanes as a scalar, for operators that broadcast scalars.</param>
	public static string Read(UsilOperand operand, UsilValueKind kind, bool allowScalar = false)
	{
		string value;
		if (operand.InlineExpression is { } inline)
		{
			value = ReadInline(operand, inline, kind, allowScalar);
		}
		else if (operand.IsImmediate)
		{
			value = Literal(operand, kind, false, allowScalar);
		}
		else if (operand.OperandType == UsilOperandType.Multiple)
		{
			List<string> parts = new(operand.Children.Length);
			foreach (UsilOperand child in operand.Children)
			{
				parts.Add(Read(child, kind));
			}
			value = $"{TypeName(kind)}{operand.GetValueCount().ToString(CultureInfo.InvariantCulture)}({string.Join(", ", parts)})";
		}
		else if (operand.LaneStorage is not null)
		{
			List<string> parts = [];
			foreach ((UsilOperand part, int[] _) in SplitByStorage(operand))
			{
				parts.Add(Read(part, kind));
			}
			value = $"{TypeName(kind)}{operand.GetValueCount().ToString(CultureInfo.InvariantCulture)}({string.Join(", ", parts)})";
		}
		else
		{
			value = Convert(operand.ToString(false, false), operand.ValueKind, kind, operand.GetValueCount());
		}
		if (operand.AbsoluteValue)
		{
			value = $"abs({value})";
		}
		if (operand.Negative)
		{
			value = $"-{Parenthesize(value)}";
		}
		return value;
	}

	/// <summary>
	/// Writes the bits of an immediate as a literal of <paramref name="kind"/>.
	/// </summary>
	/// <param name="operand">The immediate.</param>
	/// <param name="kind">The type to write.</param>
	/// <param name="plain">Writes integers as plain hexadecimal, which initializers of constant arrays need.</param>
	/// <param name="allowScalar">Writes a vector whose lanes are all equal as one scalar.</param>
	public static string Literal(UsilOperand operand, UsilValueKind kind, bool plain = false, bool allowScalar = false)
	{
		int count = operand.OperandType == UsilOperandType.ImmediateInt ? operand.ImmInt.Length : operand.ImmFloat.Length;
		List<string> lanes = new(count);
		for (int i = 0; i < count; i++)
		{
			int bits = ImmediateBits(operand, i);
			lanes.Add(kind switch
			{
				UsilValueKind.Float => UsilOperand.FormatFloat(BitConverter.Int32BitsToSingle(bits)),
				UsilValueKind.Int when !plain => FormatIntLiteral(bits),
				_ when plain => $"0x{unchecked((uint)bits):X8}u",
				_ => FormatUIntLiteral(unchecked((uint)bits)),
			});
		}
		if (lanes.Count == 1 || (allowScalar && lanes.All(l => string.Equals(l, lanes[0], StringComparison.Ordinal))))
		{
			return lanes[0];
		}
		return $"{TypeName(kind)}{lanes.Count.ToString(CultureInfo.InvariantCulture)}({string.Join(", ", lanes)})";
	}

	private static int ImmediateBits(UsilOperand operand, int lane)
	{
		return operand.OperandType == UsilOperandType.ImmediateInt
			? operand.ImmInt[lane]
			: BitConverter.SingleToInt32Bits(operand.ImmFloat[lane]);
	}

	/// <summary>
	/// Writes a signed integer literal. Large bit patterns are written as reinterpreted unsigned hexadecimal.
	/// </summary>
	public static string FormatIntLiteral(int value)
	{
		if (value is >= -65536 and <= 65536)
		{
			return value.ToString(CultureInfo.InvariantCulture);
		}
		return $"asint(0x{unchecked((uint)value):X8}u)";
	}

	/// <summary>
	/// Writes an unsigned integer literal. Bit patterns of ordinary floats are written as <c>asuint</c> of the float, which reads better in masks.
	/// </summary>
	public static string FormatUIntLiteral(uint value)
	{
		if (value <= 65536)
		{
			return $"{value.ToString(CultureInfo.InvariantCulture)}u";
		}
		if (value != 0xFFFFFFFF && !DirectX.DirectXProgramToUsil.LooksLikeInteger(value))
		{
			return $"asuint({UsilOperand.FormatFloat(BitConverter.Int32BitsToSingle(unchecked((int)value)))})";
		}
		return $"0x{value:X8}u";
	}

	private static string Convert(string value, UsilValueKind from, UsilValueKind to, int count = 1)
	{
		if (from == to)
		{
			return value;
		}
		string size = count > 1 ? count.ToString(CultureInfo.InvariantCulture) : string.Empty;
		return (from, to) switch
		{
			(UsilValueKind.Bool, UsilValueKind.Float) => $"asfloat(uint{size}({value}))",
			(UsilValueKind.Bool, _) => $"{TypeName(to)}{size}({value})",
			(_, UsilValueKind.Float) => $"asfloat({value})",
			(_, UsilValueKind.Int) => $"asint({value})",
			(_, UsilValueKind.UInt) => $"asuint({value})",
			_ => value,
		};
	}

	private static string TypeName(UsilValueKind kind)
	{
		return kind switch
		{
			UsilValueKind.Int => "int",
			UsilValueKind.UInt => "uint",
			UsilValueKind.Bool => "bool",
			_ => "float",
		};
	}

	private static string Size(UsilOperand operand)
	{
		int count = operand.GetValueCount();
		return count <= 1 ? string.Empty : count.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// Puts an expression in parentheses unless it is a single term.
	/// </summary>
	private static string Parenthesize(string value)
	{
		int depth = 0;
		for (int i = 0; i < value.Length; i++)
		{
			char c = value[i];
			if (c is '(' or '[')
			{
				depth++;
			}
			else if (c is ')' or ']')
			{
				depth--;
			}
			else if (depth == 0 && c is ' ' or '-' or '+' or '?' or '~' or '!' && !IsExponentSign(value, i))
			{
				return $"({value})";
			}
		}
		return value;
	}

	private void Assign(UsilInstruction inst, string value, UsilValueKind kind)
	{
		value = WithoutOuterParentheses(value);
		if (CaptureAssignment(inst, value, kind))
		{
			return;
		}
		UsilOperand? dest = inst.DestOperand;
		if (dest is null || dest.OperandType == UsilOperandType.Null)
		{
			return;
		}
		if (dest.LaneStorage is { } storage)
		{
			// Some components live in the uint variable and some in the float one: compute once, then store each part.
			string scratch = $"split{scratchCount++}";
			DeclareScratch(CommentString(inst), $"{TypeName(kind)}{(storage.Length > 1 ? storage.Length.ToString(CultureInfo.InvariantCulture) : string.Empty)}", scratch, value);
			foreach ((UsilOperand part, int[] positions) in SplitByStorage(dest))
			{
				string lanes = storage.Length > 1 ? $".{string.Concat(positions.Select(p => UsilConstants.MaskChars[p]))}" : string.Empty;
				AppendLine($"{CommentString(inst)}{part.ToString(false, false)} = {Convert($"{scratch}{lanes}", kind, part.ValueKind)};");
			}
			return;
		}
		AppendLine($"{CommentString(inst)}{DeclarationPrefix(inst)}{dest.ToString(false, false)} = {Convert(value, kind, dest.ValueKind)};");
	}

	/// <summary>
	/// Splits an operand with mixed storage into one operand per run of components with the same storage.
	/// </summary>
	/// <returns>The parts and, for each, the positions of its components within the original operand.</returns>
	private static List<(UsilOperand Part, int[] Positions)> SplitByStorage(UsilOperand operand)
	{
		List<(UsilOperand, int[])> parts = [];
		UsilValueKind[] storage = operand.LaneStorage ?? [];
		int start = 0;
		while (start < storage.Length)
		{
			int end = start + 1;
			while (end < storage.Length && storage[end] == storage[start])
			{
				end++;
			}
			UsilOperand part = new(operand);
			part.LaneStorage = null;
			part.Negative = false;
			part.AbsoluteValue = false;
			part.Mask = operand.Mask[start..end];
			part.IntegerStorage = storage[start] != UsilValueKind.Float;
			part.ValueKind = storage[start];
			parts.Add((part, Enumerable.Range(start, end - start).ToArray()));
			start = end;
		}
		return parts;
	}

	/// <summary>
	/// Writes a move into a register whose components have mixed storage as one move per part, so that no value passes through the other storage.
	/// </summary>
	private bool TrySplitCopy(UsilInstruction inst)
	{
		UsilOperand dest = inst.DestOperand!;
		for (int i = 0; i < inst.SrcOperands.Count; i++)
		{
			UsilOperand source = inst.SrcOperands[i];
			if (source.OperandType == UsilOperandType.Multiple || (source.Mask.Length != dest.Mask.Length && !(source.IsImmediate && source.GetValueCount() == 1)))
			{
				return false;
			}
		}
		foreach ((UsilOperand part, int[] positions) in SplitByStorage(dest))
		{
			UsilInstruction partInstruction = new();
			partInstruction.InstructionType = inst.InstructionType;
			partInstruction.Saturate = inst.Saturate;
			partInstruction.Commented = inst.Commented;
			partInstruction.DestOperand = part;
			for (int i = 0; i < inst.SrcOperands.Count; i++)
			{
				partInstruction.SrcOperands.Add(SelectLanes(inst.SrcOperands[i], positions));
			}
			WriteInstruction(partInstruction);
		}
		return true;
	}

	/// <summary>
	/// The components of an operand at the given positions of its selection.
	/// </summary>
	private static UsilOperand SelectLanes(UsilOperand operand, int[] positions)
	{
		UsilOperand result = new(operand);
		if (operand.IsImmediate)
		{
			int count = operand.GetValueCount();
			if (count == 1)
			{
				return result;
			}
			if (operand.OperandType == UsilOperandType.ImmediateInt)
			{
				result.ImmInt = positions.Select(p => operand.ImmInt[p]).ToArray();
			}
			else
			{
				result.ImmFloat = positions.Select(p => operand.ImmFloat[p]).ToArray();
			}
			result.Mask = Enumerable.Range(0, positions.Length).ToArray();
			return result;
		}
		result.Mask = positions.Select(p => operand.Mask[p]).ToArray();
		if (operand.LaneStorage is { } storage)
		{
			UsilValueKind[] selected = positions.Select(p => storage[p]).ToArray();
			if (selected.All(s => s == selected[0]))
			{
				result.LaneStorage = null;
				result.IntegerStorage = selected[0] != UsilValueKind.Float;
				result.ValueKind = selected[0];
			}
			else
			{
				result.LaneStorage = selected;
			}
		}
		return result;
	}

	private static string WrapSaturate(UsilInstruction inst, string value)
	{
		return inst.Saturate ? $"saturate({value})" : value;
	}

	private static string CommentString(UsilInstruction inst)
	{
		return inst.Commented ? "//" : string.Empty;
	}

	/// <summary>
	/// The type and space that declare the destination where <paramref name="inst"/> first writes it, such as <c>float3 </c>,
	/// or an empty string when the destination is declared with the other locals.
	/// </summary>
	private string DeclarationPrefix(UsilInstruction inst)
	{
		return functionInterface.Naming?.GetDeclarations(inliningEnabled).TryGetValue(inst, out string? type) == true ? $"{type} " : string.Empty;
	}

	/// <summary>
	/// Declares a scratch variable with its first value.
	/// </summary>
	/// <remarks>
	/// Case labels share the scope of their switch, and DXC, like C++, rejects a jump to a later case label that skips an
	/// initialized declaration; FXC accepts it. Inside a switch the declaration and the assignment are therefore two
	/// statements. Outside one the declaration keeps its initializer.
	/// </remarks>
	/// <param name="prefix">The comment prefix of the instruction, or an empty string.</param>
	/// <param name="type">The HLSL type, such as <c>uint4</c>.</param>
	/// <param name="name">The variable name.</param>
	/// <param name="value">The first value.</param>
	private void DeclareScratch(string prefix, string type, string name, string value)
	{
		if (switchDepth > 0)
		{
			AppendLine($"{prefix}{type} {name};");
			AppendLine($"{prefix}{name} = {value};");
		}
		else
		{
			AppendLine($"{prefix}{type} {name} = {value};");
		}
	}

	private void AppendLine(string line)
	{
		if (CaptureLine())
		{
			return;
		}
		stringBuilder.Append(baseIndent);
		stringBuilder.Append('\t', Math.Max(indentLevel, 0));
		stringBuilder.Append(line);
		stringBuilder.Append('\n');
	}
}
