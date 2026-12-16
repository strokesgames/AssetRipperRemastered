using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// Gives the registers of one program readable names while one entry function is written, and takes them away again.
/// </summary>
/// <remarks>
/// <para>
/// Temporary registers are split into variables (<see cref="HlslTemporaryWebs"/>), each named after its value where it is
/// recognizable (<see cref="HlslTemporaryNamer"/>) and numbered otherwise. A variable holds only the components it uses, so a
/// scalar is a <c>float</c>, and it is declared where it is first written when that write writes all of it in a block that
/// holds all of its uses. Input and output registers whose every use maps to one struct member are read and written
/// as that member (<c>i.uv</c>, <c>o.positionCS</c>), so the copies into and out of register variables disappear.
/// </para>
/// <para>
/// Only the text of the operands changes: their registers, masks and storage stay, so every decision of the writer is the
/// same, and so is every value. A program converted once can be written in several variants with different struct
/// members, so the names are set on the operands only while one function is written; <see cref="Restore"/> takes them away.
/// </para>
/// </remarks>
internal sealed partial class HlslProgramNaming
{
	private static readonly IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> Empty = new Dictionary<(int Register, int Component), HlslMemberLane>();

	private readonly UShaderProgram program;
	private readonly List<(UsilOperand Operand, UsilVariableName? Variable, UsilValueKind Kind, bool IntegerStorage)> savedOperands = [];
	private readonly List<(UsilOperand Operand, string? Name)> savedNames = [];

	private HlslProgramNaming(UShaderProgram program)
	{
		this.program = program;
	}

	/// <summary>
	/// The locals and declarations of the function, or null when the temporary registers keep their names.
	/// </summary>
	public HlslFunctionNaming? Naming { get; private set; }

	/// <summary>
	/// The input registers that are read as struct members and need no register variable.
	/// </summary>
	public HashSet<int> DirectInputs { get; } = [];

	/// <summary>
	/// The output registers that are written as struct members and need no register variable.
	/// </summary>
	public HashSet<int> DirectOutputs { get; } = [];

	/// <summary>
	/// Names the registers of <paramref name="program"/>.
	/// </summary>
	/// <param name="program">The program.</param>
	/// <param name="inputs">The member of each input register component.</param>
	/// <param name="outputs">The member of each output register component; empty when outputs keep their register variables.</param>
	/// <returns>The naming, which must be restored after the function is written.</returns>
	public static HlslProgramNaming Apply(UShaderProgram program, IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> inputs,
		IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> outputs)
	{
		HlslProgramNaming naming = new(program);
		try
		{
			naming.NameTemporaries(inputs);
			naming.NameRegisters(UsilOperandType.InputRegister, inputs, naming.DirectInputs);
			naming.NameRegisters(UsilOperandType.OutputRegister, outputs, naming.DirectOutputs);
			if (naming.DirectOutputs.Count > 0)
			{
				naming.Naming = naming.Naming is null
					? new HlslFunctionNaming(program.Locals, new Dictionary<UsilInstruction, string>(), true)
					: naming.Naming with { InitializeResult = true };
			}
		}
		catch
		{
			naming.Restore();
			throw;
		}
		return naming;
	}

	/// <summary>
	/// Writes a function whose inputs and outputs keep their register variables, with readable temporary names.
	/// </summary>
	/// <param name="program">The program.</param>
	/// <param name="functionInterface">The function's declaration, prologue and epilogue.</param>
	/// <param name="indent">The indentation.</param>
	/// <param name="unhandled">Receives the instructions the writer had no HLSL for.</param>
	public static string WriteFunction(UShaderProgram program, HlslFunctionInterface functionInterface, int indent, List<string> unhandled)
	{
		HlslProgramNaming naming = Apply(program, Empty, Empty);
		try
		{
			UShaderFunctionToHlsl writer = new(program, functionInterface with { Naming = naming.Naming }, indent);
			string text = writer.WriteFunction();
			unhandled.AddRange(writer.UnhandledInstructions);
			return text;
		}
		finally
		{
			naming.Restore();
		}
	}

	/// <summary>
	/// Gives every operand back its register name.
	/// </summary>
	public void Restore()
	{
		// In reverse, so that an operand object reached twice ends with the values it had first.
		for (int i = savedOperands.Count - 1; i >= 0; i--)
		{
			(UsilOperand operand, UsilVariableName? variable, UsilValueKind kind, bool integerStorage) = savedOperands[i];
			operand.Variable = variable;
			operand.ValueKind = kind;
			operand.IntegerStorage = integerStorage;
		}
		for (int i = savedNames.Count - 1; i >= 0; i--)
		{
			savedNames[i].Operand.MetadataName = savedNames[i].Name;
		}
		savedOperands.Clear();
		savedNames.Clear();
	}

	private void SetVariable(UsilOperand operand, UsilVariableName variable)
	{
		savedOperands.Add((operand, operand.Variable, operand.ValueKind, operand.IntegerStorage));
		operand.Variable = variable;
	}

	/// <summary>
	/// What every value of a program is computed from, or null when its temporary registers cannot be analyzed.
	/// </summary>
	/// <param name="program">The program.</param>
	/// <param name="inputNames">The member name of each input register component.</param>
	public static HlslValueTags? ComputeTags(UShaderProgram program, IReadOnlyDictionary<(int Register, int Component), string> inputNames)
	{
		HlslTemporaryWebs? webs = new HlslProgramNaming(program).AnalyzeWebs(out _);
		return webs is null ? null : HlslValueTags.Compute(program.Instructions, webs, inputNames);
	}

	/// <summary>
	/// Splits the temporary registers into variables.
	/// </summary>
	/// <param name="embedded">The operands whose names contain the text of temporary registers, with the operand of each
	/// such register, which the result includes.</param>
	private HlslTemporaryWebs? AnalyzeWebs(out List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> embedded)
	{
		// Constant buffer names already contain the text of their relative index (see UsilCBufferMetadder). Stand-in
		// operands make those reads visible to the analysis, and the text is rewritten with the new names afterwards.
		List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> owned = [];
		List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> attached = AttachEmbeddedIndices(owned);
		embedded = [.. attached, .. owned];
		try
		{
			return HlslTemporaryWebs.Analyze(program.Instructions);
		}
		finally
		{
			foreach ((UsilOperand owner, _) in attached)
			{
				owner.ArrayRelative = null;
			}
		}
	}

	private void NameTemporaries(IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> inputs)
	{
		HlslTemporaryWebs? webs = AnalyzeWebs(out List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> embedded);
		if (webs is null || webs.Variables.Count == 0)
		{
			return;
		}
		Dictionary<(int Register, int Component), string> inputNames = [];
		foreach (((int register, int component), HlslMemberLane lane) in inputs)
		{
			inputNames[(register, component)] = lane.Name;
		}
		// Values are recognized while every one is still a variable of its own, so that what a joined register holds in a
		// loop does not hide what the values outside the loop are computed from.
		HlslValueTags tags = HlslValueTags.Compute(program.Instructions, webs, inputNames);
		Dictionary<HlslTemporaryVariable, string> baseNames = HlslTemporaryNamer.Name(program.Instructions, webs, tags, inputNames);
		Dictionary<int, int> loopComponents = FindComponentsWrittenInLoops();
		webs.JoinRegisters(variable => (loopComponents.GetValueOrDefault(variable.Register) & variable.Lanes) != 0);
		// A joined register holds unrelated values, so no one value names it.
		foreach (HlslTemporaryVariable joined in webs.JoinedVariables)
		{
			baseNames.Remove(joined);
		}

		KeepRegisterShapeInBlocks(webs);
		HashSet<string> used = CollectUsedNames();
		Dictionary<HlslTemporaryVariable, UsilVariableName> variableNames = [];
		List<HlslTemporaryVariable> unnamed = [];
		foreach (HlslTemporaryVariable variable in webs.Variables)
		{
			if (!baseNames.TryGetValue(variable, out string? baseName))
			{
				unnamed.Add(variable);
				continue;
			}
			string floatName = HlslIdentifiers.MakeUnique(baseName, used);
			string integerName = variable.UsesFloatStorage && variable.UsesIntegerStorage ? HlslIdentifiers.MakeUnique(baseName + "Bits", used) : floatName;
			variableNames.Add(variable, UsilVariableName.ForLanes(floatName, integerName, variable.Lanes));
		}
		// The variables that appear in the text are numbered first, so that the numbers a reader sees follow each other;
		// variables that only values written inside expressions use are numbered after them.
		if (program.Instructions.Any(i => i.IsInlined))
		{
			Dictionary<HlslTemporaryVariable, (int First, int Last)> written = FindWrittenReferences(webs);
			unnamed = [.. unnamed.Where(written.ContainsKey), .. unnamed.Where(v => !written.ContainsKey(v))];
		}
		int generic = 0;
		foreach (HlslTemporaryVariable variable in unnamed)
		{
			while (used.Contains(GenericName(string.Empty, generic)) || used.Contains(GenericName("i", generic)))
			{
				generic++;
			}
			string floatName = GenericName(string.Empty, generic);
			string integerName = GenericName("i", generic);
			used.Add(floatName);
			used.Add(integerName);
			generic++;
			variableNames.Add(variable, UsilVariableName.ForLanes(floatName, integerName, variable.Lanes));
		}
		foreach ((UsilOperand operand, HlslTemporaryVariable variable) in webs.Operands)
		{
			SetVariable(operand, variableNames[variable]);
		}
		foreach ((UsilOperand owner, List<(Match Token, UsilOperand Operand)> tokens) in embedded)
		{
			string name = owner.MetadataName!;
			savedNames.Add((owner, name));
			// Replace from the end so that earlier token positions stay valid.
			foreach ((Match token, UsilOperand operand) in tokens.OrderByDescending(t => t.Token.Index))
			{
				name = string.Concat(name.AsSpan(0, token.Index), operand.ToString(false, false), name.AsSpan(token.Index + token.Length));
			}
			owner.MetadataName = name;
		}
		List<UsilLocal> locals = BuildLocals(webs, variableNames, false, out Dictionary<UsilInstruction, string> declarations);
		if (program.Instructions.Any(i => i.IsInlined))
		{
			List<UsilLocal> inlinedLocals = BuildLocals(webs, variableNames, true, out Dictionary<UsilInstruction, string> inlinedDeclarations);
			Naming = new HlslFunctionNaming(locals, declarations, false, inlinedLocals, inlinedDeclarations);
		}
		else
		{
			Naming = new HlslFunctionNaming(locals, declarations, false);
		}
	}

	/// <summary>
	/// The components of each temporary register that some instruction inside a loop writes, bit <c>c</c> for component <c>c</c>.
	/// </summary>
	/// <remarks>
	/// How the compiler carries values around a loop depends on which of them share a register: the moves of a recompiled
	/// loop follow the original's only when the register components the loop writes keep all of their values in one
	/// variable, as in the original program (see <see cref="HlslTemporaryWebs.JoinRegisters"/>). Splitting only the values
	/// that leave an iteration still changed the moves of some loops. Values in other components of the register, which
	/// the loop does not write, stay separate variables.
	/// </remarks>
	private Dictionary<int, int> FindComponentsWrittenInLoops()
	{
		Dictionary<int, int> components = [];
		int depth = 0;
		foreach (UsilInstruction instruction in program.Instructions)
		{
			switch (instruction.InstructionType)
			{
				case UsilInstructionType.Loop:
					depth++;
					break;
				case UsilInstructionType.EndLoop:
					depth = Math.Max(depth - 1, 0);
					break;
				default:
					if (depth > 0 && instruction.DestOperand is { OperandType: UsilOperandType.TempRegister } dest)
					{
						int lanes = components.GetValueOrDefault(dest.RegisterIndex);
						foreach (int component in dest.Mask)
						{
							lanes |= 1 << (component & 3);
						}
						components[dest.RegisterIndex] = lanes;
					}
					break;
			}
		}
		return components;
	}

	/// <summary>
	/// Gives a variable that is written inside a branch or a loop all four components of its register, at their own places.
	/// </summary>
	/// <remarks>
	/// Whether the compiler flattens a branch into conditional moves, and how it carries a value around a loop, depends on
	/// the shape of the variables the code writes there: an <c>if</c> that writes one component of a vector stays a branch
	/// where one that writes a whole scalar is flattened. Keeping the register's shape there keeps the original program's
	/// form; variables written only at the top level of the function hold just the components they use.
	/// </remarks>
	private void KeepRegisterShapeInBlocks(HlslTemporaryWebs webs)
	{
		int[] depths = new int[program.Instructions.Count];
		int depth = 0;
		for (int i = 0; i < depths.Length; i++)
		{
			UsilInstructionType type = program.Instructions[i].InstructionType;
			if (type is UsilInstructionType.EndIf or UsilInstructionType.EndLoop or UsilInstructionType.EndSwitch)
			{
				depth = Math.Max(depth - 1, 0);
			}
			depths[i] = depth;
			if (type is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Loop or UsilInstructionType.Switch)
			{
				depth++;
			}
		}
		foreach (HlslTemporaryVariable variable in webs.Variables)
		{
			if (variable.Definitions.Any(d => depths[d] > 0))
			{
				variable.Lanes = 0b1111;
			}
		}
	}

	private static string GenericName(string prefix, int number)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{prefix}tmp{number}");
	}

	/// <summary>
	/// The names a new local may not take: the shader parameters, resources and locals the program refers to.
	/// </summary>
	private HashSet<string> CollectUsedNames()
	{
		HashSet<string> used = new(StringComparer.Ordinal);
		foreach (UsilLocal local in program.Locals)
		{
			if (!IsTemporaryLocal(local))
			{
				used.Add(local.Name);
			}
		}
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.ElementLocal is not null)
			{
				used.Add(instruction.ElementLocal);
			}
			foreach (UsilOperand operand in EnumerateOperands(instruction))
			{
				if (operand.MetadataNameAssigned && operand.MetadataName is { } name)
				{
					used.Add(GetLeadingIdentifier(name));
				}
				else if (HlslNamingUtils.GetSpecialInputOutputName(operand.OperandType) is { Length: > 0 } special)
				{
					used.Add(special);
				}
			}
		}
		foreach (UsilInputOutput output in program.Outputs)
		{
			if (HlslNamingUtils.GetSpecialInputOutputName(output.SemanticName) is { Length: > 0 } special)
			{
				used.Add(special);
			}
		}
		return used;
	}

	/// <summary>
	/// The identifier an expression starts with, such as <c>_MainLightWorldToShadow</c> for <c>_MainLightWorldToShadow[0]</c>.
	/// </summary>
	private static string GetLeadingIdentifier(string expression)
	{
		int end = 0;
		while (end < expression.Length && (char.IsAsciiLetterOrDigit(expression[end]) || expression[end] == '_'))
		{
			end++;
		}
		return expression[..end];
	}

	private static bool IsTemporaryLocal(UsilLocal local)
	{
		return !local.IsArray && TemporaryLocalName().IsMatch(local.Name);
	}

	/// <summary>
	/// The locals of the function: the program's own without its temporary registers, and one per variable that is not
	/// declared where it is first written.
	/// </summary>
	/// <param name="webs">The variables.</param>
	/// <param name="names">The name of each variable.</param>
	/// <param name="inlined">Whether the values marked for inlining are written inside the expressions that read them, so that
	/// their writes and the reads that take them are not in the text (see <see cref="HlslFunctionNaming"/>).</param>
	/// <param name="declarations">Receives the instructions that declare their destination where they first write it.</param>
	private List<UsilLocal> BuildLocals(HlslTemporaryWebs webs, Dictionary<HlslTemporaryVariable, UsilVariableName> names, bool inlined, out Dictionary<UsilInstruction, string> declarations)
	{
		declarations = new Dictionary<UsilInstruction, string>(ReferenceEqualityComparer.Instance);
		(int End, bool InSwitch)[] blocks = GetBlocks(program.Instructions);
		Dictionary<HlslTemporaryVariable, (int First, int Last)>? written = inlined ? FindWrittenReferences(webs) : null;
		// The variables are declared in the order of the registers they come from, the float ones before the uint ones, as
		// the register variables were: the compiler's register allocation follows the order of the declarations, and other
		// orders change the moves of some recompiled programs.
		List<UsilLocal> floats = [];
		List<UsilLocal> integers = [];
		foreach (HlslTemporaryVariable variable in webs.Variables.OrderBy(v => v.Register))
		{
			UsilVariableName name = names[variable];
			string size = variable.Width > 1 ? variable.Width.ToString(CultureInfo.InvariantCulture) : string.Empty;
			(int First, int Last) references = (variable.FirstReference, variable.LastReference);
			if (written is not null && !written.TryGetValue(variable, out references))
			{
				// Only inlined values used the variable, so its name never appears.
				continue;
			}
			if (variable.UsesFloatStorage != variable.UsesIntegerStorage && CanDeclareAtFirstWrite(webs, variable, references.First, references.Last, blocks) is { } first)
			{
				declarations.Add(first, (variable.UsesIntegerStorage ? "uint" : "float") + size);
				continue;
			}
			if (variable.UsesFloatStorage)
			{
				floats.Add(new UsilLocal($"float{size}", name.FloatName, UsilLocalType.Vector4));
			}
			if (variable.UsesIntegerStorage)
			{
				integers.Add(new UsilLocal($"uint{size}", name.IntegerName, UsilLocalType.Vector4));
			}
		}
		List<UsilLocal> variables = [.. floats, .. integers];

		List<UsilLocal> locals = [];
		bool inserted = false;
		foreach (UsilLocal local in program.Locals)
		{
			if (IsTemporaryLocal(local))
			{
				if (!inserted)
				{
					locals.AddRange(variables);
					inserted = true;
				}
				continue;
			}
			locals.Add(local);
		}
		if (!inserted)
		{
			locals.AddRange(variables);
		}
		return locals;
	}

	/// <summary>
	/// The instruction that can declare a variable: its first reference, in a block that holds all its other references,
	/// written whole by an instruction that the writer writes as one assignment.
	/// </summary>
	/// <param name="webs">The variables.</param>
	/// <param name="variable">The variable.</param>
	/// <param name="firstReference">The index of the first instruction whose text names the variable.</param>
	/// <param name="lastReference">The index of the last instruction whose text names the variable.</param>
	/// <param name="blocks">The block of every instruction.</param>
	private UsilInstruction? CanDeclareAtFirstWrite(HlslTemporaryWebs webs, HlslTemporaryVariable variable, int firstReference, int lastReference, (int End, bool InSwitch)[] blocks)
	{
		(int end, bool inSwitch) = variable.Definitions.Count == 0 ? (0, true) : blocks[firstReference];
		if (variable.Definitions.Count == 0 || !variable.Definitions.Contains(firstReference) || inSwitch || lastReference >= end)
		{
			return null;
		}
		UsilInstruction instruction = program.Instructions[firstReference];
		UsilOperand? dest = instruction.DestOperand;
		if (dest is null || instruction.Commented || dest.LaneStorage is not null || !IsSingleAssignment(instruction)
			|| !ReferenceEquals(webs.Operands.GetValueOrDefault(dest), variable))
		{
			return null;
		}
		int lanes = 0;
		foreach (int component in dest.Mask)
		{
			lanes |= 1 << component;
		}
		return lanes == variable.Lanes && dest.Mask.Length == variable.Width ? instruction : null;
	}

	/// <summary>
	/// The first and last instruction whose text names each variable when the values marked for inlining are written inside
	/// the expressions that read them; a variable that only inlined values use is left out.
	/// </summary>
	/// <remarks>
	/// The write of an inlined value and the read that takes it as an expression do not name the register. The other reads
	/// of an inlined instruction are written inside the statement that reads its value, which follows it in the same block.
	/// </remarks>
	private Dictionary<HlslTemporaryVariable, (int First, int Last)> FindWrittenReferences(HlslTemporaryWebs webs)
	{
		Dictionary<HlslTemporaryVariable, (int First, int Last)> result = new(ReferenceEqualityComparer.Instance);
		for (int index = 0; index < program.Instructions.Count; index++)
		{
			UsilInstruction instruction = program.Instructions[index];
			foreach ((UsilOperand operand, bool isDestination) in EnumerateOperandsWithRole(instruction))
			{
				if ((isDestination && instruction.IsInlined) || operand.InlinedDefinition is not null
					|| !webs.Operands.TryGetValue(operand, out HlslTemporaryVariable? variable))
				{
					continue;
				}
				result[variable] = result.TryGetValue(variable, out (int First, int Last) range)
					? (Math.Min(range.First, index), Math.Max(range.Last, index))
					: (index, index);
			}
		}
		return result;
	}

	/// <summary>
	/// Whether the HLSL writer writes an instruction as exactly one assignment of its destination.
	/// </summary>
	private static bool IsSingleAssignment(UsilInstruction instruction)
	{
		if (instruction.InstructionType == UsilInstructionType.Intrinsic)
		{
			// A call with a result is assigned once, as the writer of the readable forms requires of inlined calls.
			return instruction.Intrinsic is { ResultKind: not null, WideResult: UsilWideKind.None };
		}
		UsilInstructionType type = instruction.InstructionType;
		return type is UsilInstructionType.Move or UsilInstructionType.MoveConditional or UsilInstructionType.Add or UsilInstructionType.Subtract
			or UsilInstructionType.Multiply or UsilInstructionType.Divide or UsilInstructionType.Remainder or UsilInstructionType.MultiplyAdd
			or UsilInstructionType.And or UsilInstructionType.Or or UsilInstructionType.Xor or UsilInstructionType.Not
			or UsilInstructionType.Minimum or UsilInstructionType.Maximum or UsilInstructionType.SquareRoot or UsilInstructionType.SquareRootReciprocal
			or UsilInstructionType.Logarithm2 or UsilInstructionType.Exponent2 or UsilInstructionType.ToThePower or UsilInstructionType.Reciprocal
			or UsilInstructionType.Fractional or UsilInstructionType.Floor or UsilInstructionType.Ceiling or UsilInstructionType.Round
			or UsilInstructionType.Truncate or UsilInstructionType.Sine or UsilInstructionType.Cosine
			or UsilInstructionType.DerivativeRenderTargetX or UsilInstructionType.DerivativeRenderTargetY
			or UsilInstructionType.DerivativeRenderTargetXCoarse or UsilInstructionType.DerivativeRenderTargetYCoarse
			or UsilInstructionType.DerivativeRenderTargetXFine or UsilInstructionType.DerivativeRenderTargetYFine
			or UsilInstructionType.IntToFloat or UsilInstructionType.UIntToFloat or UsilInstructionType.FloatToInt or UsilInstructionType.FloatToUInt
			or UsilInstructionType.ShiftLeft or UsilInstructionType.ShiftRight or UsilInstructionType.BitFieldExtractUnsigned
			or UsilInstructionType.BitFieldExtractSigned or UsilInstructionType.BitFieldInsert or UsilInstructionType.BitReverse
			or UsilInstructionType.CountBits or UsilInstructionType.FirstBitLow or UsilInstructionType.FirstBitHigh
			or UsilInstructionType.FirstBitHighSigned or UsilInstructionType.HalfToFloat or UsilInstructionType.FloatToHalf
			or UsilInstructionType.DotProduct2 or UsilInstructionType.DotProduct3 or UsilInstructionType.DotProduct4
			or UsilInstructionType.Equal or UsilInstructionType.NotEqual or UsilInstructionType.LessThan or UsilInstructionType.LessThanOrEqual
			or UsilInstructionType.GreaterThan or UsilInstructionType.GreaterThanOrEqual or UsilInstructionType.Sample
			or UsilInstructionType.SampleLODBias or UsilInstructionType.SampleLOD or UsilInstructionType.SampleComparison
			or UsilInstructionType.SampleComparisonLODZero or UsilInstructionType.SampleDerivative or UsilInstructionType.Gather
			or UsilInstructionType.GatherComparison or UsilInstructionType.LoadResource or UsilInstructionType.LoadResourceMultisampled;
	}

	/// <summary>
	/// The block every instruction is in: the index after its last instruction, and whether the block is inside a switch.
	/// </summary>
	/// <remarks>
	/// Blocks are the function body, the two branches of an <c>if</c>, a loop body and a switch body. A declaration in a block
	/// is visible to the rest of the block; one inside a switch is not written, because a jump to a later case label may not
	/// skip an initialized declaration (see <see cref="UShaderFunctionToHlsl"/>).
	/// </remarks>
	private static (int End, bool InSwitch)[] GetBlocks(List<UsilInstruction> instructions)
	{
		int[] ends = new int[instructions.Count];
		Stack<int> open = new();
		for (int i = 0; i < instructions.Count; i++)
		{
			switch (instructions[i].InstructionType)
			{
				case UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Loop or UsilInstructionType.Switch:
					open.Push(i);
					break;
				case UsilInstructionType.Else when open.Count > 0:
					ends[open.Pop()] = i;
					open.Push(i);
					break;
				case UsilInstructionType.EndIf or UsilInstructionType.EndLoop or UsilInstructionType.EndSwitch when open.Count > 0:
					ends[open.Pop()] = i;
					break;
			}
		}

		(int End, bool InSwitch)[] blocks = new (int, bool)[instructions.Count];
		Stack<(int End, bool InSwitch)> frames = new();
		frames.Push((instructions.Count, false));
		for (int i = 0; i < instructions.Count; i++)
		{
			UsilInstructionType type = instructions[i].InstructionType;
			if (type is UsilInstructionType.Else or UsilInstructionType.EndIf or UsilInstructionType.EndLoop or UsilInstructionType.EndSwitch
				&& frames.Count > 1)
			{
				frames.Pop();
			}
			blocks[i] = frames.Peek();
			if (type is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Loop or UsilInstructionType.Switch
				or UsilInstructionType.Else)
			{
				frames.Push((ends[i], frames.Peek().InSwitch || type == UsilInstructionType.Switch));
			}
		}
		return blocks;
	}

	/// <summary>
	/// Names the input or output registers whose every use maps to one struct member.
	/// </summary>
	private void NameRegisters(UsilOperandType type, IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> lanes, HashSet<int> direct)
	{
		if (lanes.Count == 0)
		{
			return;
		}
		Dictionary<int, List<(UsilOperand Operand, HlslMemberLane Member)>> uses = [];
		HashSet<int> rejected = [];
		foreach (UsilInstruction instruction in program.Instructions)
		{
			foreach ((UsilOperand operand, bool isDestination) in EnumerateOperandsWithRole(instruction))
			{
				if (operand.OperandType != type)
				{
					continue;
				}
				// Inputs are only read and outputs only written in place of their registers.
				bool wrongRole = type == UsilOperandType.InputRegister ? isDestination : !isDestination;
				if (wrongRole || GetMember(operand, lanes) is not { } member)
				{
					rejected.Add(operand.RegisterIndex);
					continue;
				}
				if (!uses.TryGetValue(operand.RegisterIndex, out List<(UsilOperand, HlslMemberLane)>? list))
				{
					list = [];
					uses.Add(operand.RegisterIndex, list);
				}
				list.Add((operand, member));
			}
		}
		// A register the program never uses needs no variable either: its members stay as they start.
		foreach ((int register, int _) in lanes.Keys)
		{
			if (!uses.ContainsKey(register) && !rejected.Contains(register))
			{
				direct.Add(register);
			}
		}
		foreach ((int register, List<(UsilOperand Operand, HlslMemberLane Member)> list) in uses)
		{
			if (rejected.Contains(register))
			{
				continue;
			}
			direct.Add(register);
			foreach ((UsilOperand operand, HlslMemberLane member) in list)
			{
				int[] map = [-1, -1, -1, -1];
				for (int component = 0; component < 4; component++)
				{
					if (lanes.TryGetValue((register, component), out HlslMemberLane? lane) && lane.Expression == member.Expression)
					{
						map[component] = lane.Component;
					}
				}
				SetVariable(operand, new UsilVariableName(member.Expression, member.Expression, map, member.Width));
				operand.ValueKind = member.Kind;
				operand.IntegerStorage = member.Kind != UsilValueKind.Float;
			}
		}
	}

	/// <summary>
	/// The one member all components of a register operand belong to, or null.
	/// </summary>
	private static HlslMemberLane? GetMember(UsilOperand operand, IReadOnlyDictionary<(int Register, int Component), HlslMemberLane> lanes)
	{
		if (operand.Mask.Length == 0 || operand.ArrayRelative is not null || operand.MetadataNameAssigned || operand.LaneStorage is not null
			|| !operand.DisplayMask || operand.Variable is not null)
		{
			return null;
		}
		HlslMemberLane? member = null;
		foreach (int component in operand.Mask)
		{
			if (!lanes.TryGetValue((operand.RegisterIndex, component), out HlslMemberLane? lane) || !lane.CanAccessDirectly
				|| (member is not null && lane.Expression != member.Expression))
			{
				return null;
			}
			member = lane;
		}
		return member;
	}

	/// <summary>
	/// Attaches a stand-in operand for each temporary register named in the text of a constant buffer name.
	/// </summary>
	/// <param name="owned">Receives the operands whose names contain the text of the index operand they still have.</param>
	private List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> AttachEmbeddedIndices(List<(UsilOperand Owner, List<(Match Token, UsilOperand Operand)> Tokens)> owned)
	{
		List<(UsilOperand, List<(Match, UsilOperand)>)> result = [];
		foreach (UsilInstruction instruction in program.Instructions)
		{
			foreach (UsilOperand operand in EnumerateOperands(instruction))
			{
				if (!operand.MetadataNameAssigned || operand.MetadataName is not { } name || !name.Contains("tmp", StringComparison.Ordinal))
				{
					continue;
				}
				List<(Match, UsilOperand)> tokens = [];
				if (operand.ArrayRelative is not null)
				{
					// The name was written from an index the operand still has (see HlslStageChainWriter); that operand is
					// analyzed like any other, and its token is rewritten with its new name.
					if (operand.ArrayRelative.OperandType == UsilOperandType.TempRegister && EmbeddedTemporary().Matches(name) is { Count: 1 } own)
					{
						owned.Add((operand, [(own[0], operand.ArrayRelative)]));
					}
					continue;
				}
				foreach (Match match in EmbeddedTemporary().Matches(name))
				{
					UsilOperand standIn = new();
					standIn.OperandType = UsilOperandType.TempRegister;
					standIn.RegisterIndex = int.Parse(match.Groups["register"].Value, CultureInfo.InvariantCulture);
					standIn.Mask = match.Groups["mask"].Success ? [.. match.Groups["mask"].Value.Select(c => Array.IndexOf(UsilConstants.MaskChars, c))] : [0, 1, 2, 3];
					standIn.IntegerStorage = match.Groups["integer"].Value.Length > 0;
					standIn.ValueKind = standIn.IntegerStorage ? UsilValueKind.UInt : UsilValueKind.Float;
					tokens.Add((match, standIn));
				}
				if (tokens.Count == 0)
				{
					continue;
				}
				UsilOperand standIns = new();
				standIns.OperandType = UsilOperandType.Multiple;
				standIns.Children = [.. tokens.Select(t => t.Item2)];
				operand.ArrayRelative = standIns;
				result.Add((operand, tokens));
			}
		}
		return result;
	}

	/// <summary>
	/// Every operand of an instruction, including relative indices and the parts of combined operands.
	/// </summary>
	private static IEnumerable<UsilOperand> EnumerateOperands(UsilInstruction instruction)
	{
		return EnumerateOperandsWithRole(instruction).Select(o => o.Operand);
	}

	private static IEnumerable<(UsilOperand Operand, bool IsDestination)> EnumerateOperandsWithRole(UsilInstruction instruction)
	{
		List<(UsilOperand, bool)> result = [];
		if (instruction.DestOperand is { } dest)
		{
			Add(result, dest, true);
		}
		foreach (UsilOperand source in instruction.SrcOperands)
		{
			Add(result, source, false);
		}
		return result;

		static void Add(List<(UsilOperand, bool)> result, UsilOperand operand, bool isDestination)
		{
			result.Add((operand, isDestination));
			if (operand.ArrayRelative is not null)
			{
				Add(result, operand.ArrayRelative, false);
			}
			foreach (UsilOperand child in operand.Children)
			{
				Add(result, child, isDestination);
			}
		}
	}

	[GeneratedRegex(@"^i?tmp[0-9]+$")]
	private static partial Regex TemporaryLocalName();

	[GeneratedRegex(@"(?<![A-Za-z0-9_.])(?<integer>i?)tmp(?<register>[0-9]+)(?:\.(?<mask>[xyzw]{1,4}))?(?![A-Za-z0-9_])")]
	private static partial Regex EmbeddedTemporary();
}
