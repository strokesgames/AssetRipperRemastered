using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using AssetRipper.ShaderDecompiler.Usil;
using static AssetRipper.Export.Tests.ShaderDecompiler.Naming.HlslTemporaryWebsTests;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Naming;

/// <summary>
/// Tests for how the names of one program are set and taken away, and for the shapes its variables are declared with.
/// </summary>
internal class HlslProgramNamingTests
{
	private static readonly Dictionary<(int Register, int Component), HlslMemberLane> NoMembers = [];

	[Test]
	public async Task TopLevelScalarIsDeclaredWhereItIsWritten()
	{
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.DotProduct3, Temp(0, 3), Input(0, 0, 1, 2), Input(0, 0, 1, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 3)));

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(naming.Naming!.Declarations[program.Instructions[0]]).IsEqualTo("float");
				await Assert.That(program.Instructions[1].SrcOperands[0].ToString()).IsEqualTo("tmp0").Because("a scalar is written without a swizzle");
				await Assert.That(naming.Naming.Locals.Any(l => l.Name.StartsWith("tmp", StringComparison.Ordinal))).IsFalse();
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task InlinedFirstWriteLeavesTheDeclarationToTheFirstStatement()
	{
		// tmp0.x = in0.x * in0.y is written inside the addition, which updates tmp0.x: with inlining, the addition is the
		// first statement that names the variable, and without it the product is.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.Multiply, Temp(0, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Temp(0, 0), Temp(0, 0), Input(0, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Output(0, 1), Temp(0, 0)));
		program.Instructions[0].IsInlined = true;
		program.Instructions[1].SrcOperands[0].InlinedDefinition = program.Instructions[0];

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(naming.Naming!.GetDeclarations(true).ContainsKey(program.Instructions[1])).IsTrue();
				await Assert.That(naming.Naming.GetDeclarations(true).ContainsKey(program.Instructions[0])).IsFalse();
				await Assert.That(naming.Naming.GetDeclarations(false).ContainsKey(program.Instructions[0])).IsTrue();
				await Assert.That(naming.Naming.GetDeclarations(false).ContainsKey(program.Instructions[1])).IsFalse();
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task VariableOnlyInlinedValuesUseIsNotDeclared()
	{
		// tmp1.x is written and read only inside the expression of the move to the output.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 3)),
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(1, 0)),
			Instruction(UsilInstructionType.EndIf, null));
		program.Instructions[1].IsInlined = true;
		program.Instructions[2].SrcOperands[0].InlinedDefinition = program.Instructions[1];

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(naming.Naming!.GetLocals(true).Any(l => l.Name.StartsWith("tmp", StringComparison.Ordinal))).IsFalse();
				await Assert.That(naming.Naming.GetLocals(false).Any(l => l.Name.StartsWith("tmp", StringComparison.Ordinal))).IsTrue()
					.Because("a value written in a branch is declared with the other locals when it is a statement");
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task VariablesDeclaredWithTheOtherLocalsShareOneStatementPerType()
	{
		// Both values are written in a branch, so both keep the shape of their registers and are declared at the top.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(0, 0), Immediate(1.0f)),
			Instruction(UsilInstructionType.Move, Temp(1, 1), Immediate(2.0f)),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Output(0, 1), Temp(1, 1)));

		string text = HlslProgramNaming.WriteFunction(program, new HlslFunctionInterface("void f()", "void", [], []), 0, []);

		using (Assert.Multiple())
		{
			await Assert.That(text).Contains("\tfloat4 tmp0, tmp1;\n");
			await Assert.That(text).DoesNotContain("float4 tmp1;");
		}
	}

	[Test]
	public async Task VariablesThatAppearInTheTextAreNumberedFirst()
	{
		// tmp1.x only holds a value written inside the expression that reads it, so the variable that appears gets tmp0.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.Multiply, Temp(1, 0), Input(0, 0), Input(0, 1)),
			Instruction(UsilInstructionType.Add, Temp(0, 0), Temp(1, 0), Input(0, 2)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Output(0, 1), Temp(0, 0)));
		program.Instructions[0].IsInlined = true;
		program.Instructions[1].SrcOperands[0].InlinedDefinition = program.Instructions[0];

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(program.Instructions[1].DestOperand!.ToString()).IsEqualTo("tmp0");
				await Assert.That(program.Instructions[0].DestOperand!.ToString()).IsEqualTo("tmp1");
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task VariableWrittenInABranchKeepsTheShapeOfItsRegister()
	{
		// if (in0.x) tmp1.y = 1 else tmp1.y = 2; out0.x = tmp1.y: the compiler keeps such a branch when it writes a component.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.IfTrue, null, Input(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(1, 1), Immediate(1.0f)),
			Instruction(UsilInstructionType.Else, null),
			Instruction(UsilInstructionType.Move, Temp(1, 1), Immediate(2.0f)),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(1, 1)));

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(naming.Naming!.Locals.Single(l => l.Name == "tmp0").Type).IsEqualTo("float4");
				await Assert.That(program.Instructions[1].DestOperand!.ToString()).IsEqualTo("tmp0.y");
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task ComponentsALoopWritesStayOneVariable()
	{
		// tmp0.x holds an unrelated value before the loop and then the loop's counter: both stay in one variable. tmp0.y,
		// which the loop does not write, is a variable of its own.
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.Move, Temp(0, 0), Input(0, 0)),
			Instruction(UsilInstructionType.Move, Output(0, 0), Temp(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(0, 1), Input(0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 1), Temp(0, 1)),
			Instruction(UsilInstructionType.Move, Temp(0, 0), Immediate(0.0f)),
			Instruction(UsilInstructionType.Loop, null),
			Instruction(UsilInstructionType.IfTrue, null, Temp(0, 0)),
			Instruction(UsilInstructionType.Break, null),
			Instruction(UsilInstructionType.EndIf, null),
			Instruction(UsilInstructionType.Add, Temp(0, 0), Temp(0, 0), Immediate(1.0f)),
			Instruction(UsilInstructionType.EndLoop, null),
			Instruction(UsilInstructionType.Move, Output(0, 2), Temp(0, 0)));

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			using (Assert.Multiple())
			{
				await Assert.That(program.Instructions[0].DestOperand!.ToString()).IsEqualTo(program.Instructions[9].DestOperand!.ToString())
					.Because("the value before the loop and the counter share the component the loop writes");
				await Assert.That(program.Instructions[0].DestOperand!.ToString()).EndsWith(".x");
				await Assert.That(program.Instructions[2].DestOperand!.ToString()).DoesNotStartWith(program.Instructions[0].DestOperand!.ToString()[..^2]);
			}
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	[Arguments(false, "baseColor")]
	[Arguments(true, "tmp0")]
	public async Task SampleIsNamedOnlyWhileTheVariableHoldsIt(bool replaced, string expected)
	{
		// tmp0 = _MainTex.Sample(...); [tmp0.xyz = in1.xyz;] out0 = tmp0: once other values replace the sample's components,
		// the variable is no longer the sample.
		UsilOperand texture = new();
		texture.OperandType = UsilOperandType.ResourceRegister;
		texture.MetadataName = "_MainTex";
		texture.MetadataNameAssigned = true;
		texture.Mask = [0, 1, 2, 3];
		UsilOperand sampler = new();
		sampler.OperandType = UsilOperandType.SamplerRegister;
		sampler.MetadataName = "sampler_MainTex";
		sampler.MetadataNameAssigned = true;
		List<UsilInstruction> instructions = [Instruction(UsilInstructionType.Sample, Temp(0, 0, 1, 2, 3), Input(0, 0, 1), texture, sampler)];
		if (replaced)
		{
			instructions.Add(Instruction(UsilInstructionType.Move, Temp(0, 0, 1, 2), Input(1, 0, 1, 2)));
		}
		instructions.Add(Instruction(UsilInstructionType.Move, Output(0, 0, 1, 2, 3), Temp(0, 0, 1, 2, 3)));
		UShaderProgram program = Program([.. instructions]);

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			await Assert.That(program.Instructions[^1].SrcOperands[0].ToString()).IsEqualTo(expected);
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task LocalsAreDeclaredInRegisterOrderWithFloatsFirst()
	{
		// The compiler's register allocation follows the order of the declarations, so they keep the order of the registers.
		UsilOperand integerX = Temp(2, 0);
		UsilOperand integerY = Temp(2, 1);
		UsilOperand integerXy = Temp(2, 0, 1);
		foreach (UsilOperand operand in (UsilOperand[])[integerX, integerY, integerXy])
		{
			operand.IntegerStorage = true;
			operand.ValueKind = UsilValueKind.UInt;
		}
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.Move, Temp(1, 0), Input(0, 0)),
			Instruction(UsilInstructionType.Move, Temp(1, 1), Input(0, 1)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1), Temp(1, 0, 1)),
			Instruction(UsilInstructionType.Move, integerX, Input(0, 2)),
			Instruction(UsilInstructionType.Move, integerY, Input(0, 3)),
			Instruction(UsilInstructionType.Move, Output(1, 0, 1), integerXy),
			Instruction(UsilInstructionType.Move, Temp(0, 0), Input(1, 0)),
			Instruction(UsilInstructionType.Move, Temp(0, 1), Input(1, 1)),
			Instruction(UsilInstructionType.Move, Output(2, 0, 1), Temp(0, 0, 1)));

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, NoMembers);
		try
		{
			string[] order = [.. naming.Naming!.Locals.Select(l => l.Name)];
			string register0 = program.Instructions[6].DestOperand!.ToString()[..^2];
			string register1 = program.Instructions[0].DestOperand!.ToString()[..^2];
			string register2 = integerX.ToString()[..^2];
			await Assert.That(order.SequenceEqual([register0, register1, register2])).IsTrue().Because(string.Join(", ", order));
		}
		finally
		{
			naming.Restore();
		}
	}

	[Test]
	public async Task RestoreGivesOperandsBackTheirRegisterNames()
	{
		UShaderProgram program = Program(
			Instruction(UsilInstructionType.Multiply, Temp(3, 0, 1), Input(0, 0, 1), Immediate(2.0f)),
			Instruction(UsilInstructionType.Move, Output(0, 0, 1), Temp(3, 0, 1)));
		Dictionary<(int Register, int Component), HlslMemberLane> outputs = [];
		outputs[(0, 0)] = new HlslMemberLane("o.uv", "uv", 0, 2, UsilValueKind.Float, true);
		outputs[(0, 1)] = new HlslMemberLane("o.uv", "uv", 1, 2, UsilValueKind.Float, true);

		HlslProgramNaming naming = HlslProgramNaming.Apply(program, NoMembers, outputs);
		string named = program.Instructions[1].DestOperand!.ToString();
		naming.Restore();

		using (Assert.Multiple())
		{
			await Assert.That(named).IsEqualTo("o.uv");
			await Assert.That(naming.DirectOutputs).Contains(0);
			await Assert.That(program.Instructions[1].DestOperand!.ToString()).IsEqualTo("out0.xy");
			await Assert.That(program.Instructions[0].DestOperand!.ToString()).IsEqualTo("tmp3.xy");
		}
	}

	private static UShaderProgram Program(params UsilInstruction[] instructions)
	{
		UShaderProgram program = new();
		program.Instructions.AddRange(instructions);
		return program;
	}
}
