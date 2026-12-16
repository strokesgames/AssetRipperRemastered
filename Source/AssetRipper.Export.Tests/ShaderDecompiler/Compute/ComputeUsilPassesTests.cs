using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Tests for the passes over converted kernels: the loop exits of structured control flow, the shared <c>$Globals</c>
/// layout of kernels whose compiler laid it out for each kernel alone, merged word loads, unread address arithmetic and
/// folded counter decrements.
/// </summary>
internal class ComputeUsilPassesTests
{
	[Test]
	public async Task SelectionsThatOnlyBreakBecomeConditionalJumpsAndATrailingContinueIsRemoved()
	{
		UShaderProgram program = new();
		program.Instructions.AddRange(
		[
			Control(UsilInstructionType.Loop),
			Control(UsilInstructionType.IfTrue),
			Control(UsilInstructionType.Break),
			Control(UsilInstructionType.EndIf),
			Control(UsilInstructionType.IfFalse),
			Control(UsilInstructionType.Continue),
			Control(UsilInstructionType.Else),
			Control(UsilInstructionType.Break),
			Control(UsilInstructionType.EndIf),
			Control(UsilInstructionType.Continue),
			Control(UsilInstructionType.EndLoop),
		]);

		UsilConditionalJumpFixer.Apply(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Select(i => i.InstructionType)).IsEquivalentTo(
			[
				UsilInstructionType.Loop,
				UsilInstructionType.IfTrue,
				UsilInstructionType.Break,
				UsilInstructionType.EndIf,
				UsilInstructionType.IfFalse,
				UsilInstructionType.Continue,
				UsilInstructionType.Else,
				UsilInstructionType.Break,
				UsilInstructionType.EndIf,
				UsilInstructionType.EndLoop,
			], CollectionOrdering.Matching);
			await Assert.That(program.Instructions[1].IsConditionalJump).IsTrue();
			await Assert.That(program.Instructions[4].IsConditionalJump).IsFalse();
		}
	}

	[Test]
	public async Task GlobalsOfKernelsGetOneLayoutInTheOrderTheKernelsReadThem()
	{
		List<ShaderParameters>? merged = ComputeGlobalsLayout.Merge(
		[
			(new UShaderProgram(), Globals(("_Count", ShaderParamType.UInt, 1, 0))),
			(new UShaderProgram(), Globals(("_Count", ShaderParamType.UInt, 1, 0), ("_DeltaTime", ShaderParamType.Float, 1, 4))),
			(new UShaderProgram(), Globals(("_Tint", ShaderParamType.Float, 4, 0))),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(merged).IsNotNull();
			foreach (ShaderParameters parameters in merged!)
			{
				ConstantBuffer globals = parameters.ConstantBuffers.Single();
				await Assert.That(globals.Size).IsEqualTo(32);
				await Assert.That(globals.Parameters.Select(p => $"{p.Name}@{p.Index}")).IsEquivalentTo(["_Count@0", "_DeltaTime@4", "_Tint@16"]);
			}
		}
	}

	[Test]
	public async Task GlobalsAreKeptWhenAKernelReadsThemWithoutAName()
	{
		UShaderProgram unnamed = new();
		UsilInstruction move = Control(UsilInstructionType.Move);
		UsilOperand read = new();
		read.OperandType = UsilOperandType.ConstantBuffer;
		read.RegisterIndex = 0;
		read.Mask = [0];
		move.SrcOperands.Add(read);
		unnamed.Instructions.Add(move);

		List<ShaderParameters>? merged = ComputeGlobalsLayout.Merge(
		[
			(new UShaderProgram(), Globals(("_Count", ShaderParamType.UInt, 1, 0))),
			(unnamed, Globals(("_Tint", ShaderParamType.Float, 4, 0))),
		]);

		await Assert.That(merged).IsNull();
	}

	[Test]
	public async Task GlobalsAreKeptWhenKernelsGiveAVariableDifferentTypes()
	{
		List<ShaderParameters>? merged = ComputeGlobalsLayout.Merge(
		[
			(new UShaderProgram(), Globals(("_Value", ShaderParamType.UInt, 1, 0))),
			(new UShaderProgram(), Globals(("_Value", ShaderParamType.Float, 4, 0))),
		]);

		await Assert.That(merged).IsNull();
	}

	[Test]
	[Arguments(false, 1)]
	[Arguments(true, 2)]
	public async Task WordLoadsOfConsecutiveWordsBecomeOneLoadUnlessMemoryIsWrittenBetweenThem(bool storeBetween, int expectedLoads)
	{
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.LoadResourceRaw, Register(UsilOperandType.TempRegister, 0, 0), Register(UsilOperandType.TempRegister, 1, 0), Register(UsilOperandType.UavRegister, 0, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 2, 0), Register(UsilOperandType.TempRegister, 1, 0), Immediate(4)));
		if (storeBetween)
		{
			program.Instructions.Add(Instruction(UsilInstructionType.StoreRaw, null, Register(UsilOperandType.UavRegister, 0, 0), Register(UsilOperandType.TempRegister, 2, 0), Immediate(7)));
		}
		program.Instructions.Add(Instruction(UsilInstructionType.LoadResourceRaw, Register(UsilOperandType.TempRegister, 3, 0), Register(UsilOperandType.TempRegister, 2, 0), Register(UsilOperandType.UavRegister, 0, 0)));

		UsilRawLoadMerger.Apply(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.LoadResourceRaw)).IsEqualTo(expectedLoads);
			if (!storeBetween)
			{
				UsilInstruction load = program.Instructions[0];
				await Assert.That(load.DestOperand!.RegisterIndex).IsEqualTo(4);
				await Assert.That(load.SrcOperands[1].Mask).IsEquivalentTo([0, 1], CollectionOrdering.Matching);
				await Assert.That(program.Instructions.Select(i => i.InstructionType)).IsEquivalentTo(
					[UsilInstructionType.LoadResourceRaw, UsilInstructionType.Move, UsilInstructionType.Add, UsilInstructionType.Move], CollectionOrdering.Matching);
				await Assert.That(program.Locals.Single().Name).IsEqualTo("tmp4");
			}
		}
	}

	[Test]
	public async Task UnreadIntegerArithmeticIsRemovedAndTheTemporariesAreNumberedAgain()
	{
		UShaderProgram program = new();
		for (int i = 0; i < 5; i++)
		{
			program.Locals.Add(new UsilLocal("float4", $"tmp{i}", UsilLocalType.Vector4));
		}
		program.Instructions.AddRange(
		[
			Instruction(UsilInstructionType.Move, Register(UsilOperandType.TempRegister, 0, 0), Immediate(16)),
			// The word index a raw access no longer reads, and the sum of it.
			Integer(UsilInstructionType.ShiftRight, Register(UsilOperandType.TempRegister, 1, 0), Register(UsilOperandType.TempRegister, 0, 0), Immediate(2)),
			Integer(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 2, 0), Register(UsilOperandType.TempRegister, 1, 0), Immediate(1)),
			Integer(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 3, 0), Register(UsilOperandType.TempRegister, 0, 0), Immediate(4)),
			Instruction(UsilInstructionType.StoreRaw, null, Register(UsilOperandType.UavRegister, 0, 0), Register(UsilOperandType.TempRegister, 3, 0), Register(UsilOperandType.TempRegister, 0, 0)),
			// Floating-point arithmetic is left alone.
			Instruction(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 4, 0), Register(UsilOperandType.TempRegister, 0, 0), Immediate(8)),
		]);

		int removed = UsilDeadIntegerArithmeticRemover.Apply(program);

		using (Assert.Multiple())
		{
			await Assert.That(removed).IsEqualTo(2);
			await Assert.That(program.Instructions.Select(i => i.InstructionType)).IsEquivalentTo(
				[UsilInstructionType.Move, UsilInstructionType.Add, UsilInstructionType.StoreRaw, UsilInstructionType.Add], CollectionOrdering.Matching);
			await Assert.That(program.Instructions[1].DestOperand!.RegisterIndex).IsEqualTo(1);
			await Assert.That(program.Instructions[2].SrcOperands[1].RegisterIndex).IsEqualTo(1);
			await Assert.That(program.Instructions[3].DestOperand!.RegisterIndex).IsEqualTo(2);
			await Assert.That(program.Locals.Select(l => l.Name)).IsEquivalentTo(["tmp0", "tmp1", "tmp2"], CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task ArithmeticALaterLoopIterationReadsIsKept()
	{
		UShaderProgram program = new();
		program.Locals.Add(new UsilLocal("float4", "tmp0", UsilLocalType.Vector4));
		program.Instructions.AddRange(
		[
			Instruction(UsilInstructionType.Move, Register(UsilOperandType.TempRegister, 0, 0), Immediate(0)),
			Control(UsilInstructionType.Loop),
			Instruction(UsilInstructionType.IfTrue, null, Register(UsilOperandType.TempRegister, 0, 0)),
			Control(UsilInstructionType.Break),
			Control(UsilInstructionType.EndIf),
			Integer(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 0, 0), Register(UsilOperandType.TempRegister, 0, 0), Immediate(1)),
			Control(UsilInstructionType.EndLoop),
		]);

		int removed = UsilDeadIntegerArithmeticRemover.Apply(program);

		using (Assert.Multiple())
		{
			await Assert.That(removed).IsEqualTo(0);
			await Assert.That(program.Instructions).Count().IsEqualTo(7);
		}
	}

	[Test]
	[Arguments("none", true)]
	[Arguments("sum read elsewhere", false)]
	[Arguments("target read between", false)]
	public async Task TheCountADecrementIsAddedOneToAndThenSubtractedOneFromIsTheDecrementsResult(string interference, bool folded)
	{
		UShaderProgram program = new();
		program.Instructions.Add(Instruction(UsilInstructionType.DecrementCounter, Register(UsilOperandType.TempRegister, 0, 0), Register(UsilOperandType.UavRegister, 0, 0)));
		program.Instructions.Add(Integer(UsilInstructionType.Add, Register(UsilOperandType.TempRegister, 1, 0), Register(UsilOperandType.TempRegister, 0, 0), Immediate(1)));
		if (interference == "target read between")
		{
			program.Instructions.Add(Instruction(UsilInstructionType.StoreRaw, null, Register(UsilOperandType.UavRegister, 1, 0), Immediate(0), Register(UsilOperandType.TempRegister, 2, 0)));
		}
		program.Instructions.Add(Integer(UsilInstructionType.Subtract, Register(UsilOperandType.TempRegister, 2, 0), Register(UsilOperandType.TempRegister, 1, 0), Immediate(1)));
		if (interference == "sum read elsewhere")
		{
			program.Instructions.Add(Instruction(UsilInstructionType.StoreRaw, null, Register(UsilOperandType.UavRegister, 1, 0), Immediate(0), Register(UsilOperandType.TempRegister, 1, 0)));
		}
		program.Instructions.Add(Instruction(UsilInstructionType.LoadResourceStructured, Register(UsilOperandType.TempRegister, 3, 0), Register(UsilOperandType.TempRegister, 2, 0), Immediate(0), Register(UsilOperandType.UavRegister, 0, 0)));
		int count = program.Instructions.Count;

		UsilCounterDecrementFolder.Apply(program.Instructions);

		using (Assert.Multiple())
		{
			await Assert.That(program.Instructions.Count).IsEqualTo(folded ? count - 2 : count);
			if (folded)
			{
				await Assert.That(program.Instructions.Select(i => i.InstructionType)).IsEquivalentTo(
					[UsilInstructionType.DecrementCounter, UsilInstructionType.LoadResourceStructured], CollectionOrdering.Matching);
				await Assert.That(program.Instructions[0].DestOperand!.RegisterIndex).IsEqualTo(2);
			}
		}
	}

	private static UsilInstruction Integer(UsilInstructionType type, UsilOperand destination, params UsilOperand[] sources)
	{
		UsilInstruction instruction = Instruction(type, destination, sources);
		instruction.IsIntVariant = true;
		instruction.IsIntUnsigned = true;
		return instruction;
	}

	private static UsilInstruction Instruction(UsilInstructionType type, UsilOperand? destination, params UsilOperand[] sources)
	{
		UsilInstruction instruction = Control(type);
		instruction.DestOperand = destination;
		instruction.SrcOperands.AddRange(sources);
		return instruction;
	}

	private static UsilOperand Register(UsilOperandType type, int register, params int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = register;
		operand.Mask = mask;
		return operand;
	}

	private static UsilOperand Immediate(int value)
	{
		UsilOperand operand = new(value);
		operand.Mask = [0];
		return operand;
	}

	private static UsilInstruction Control(UsilInstructionType type)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		return instruction;
	}

	private static ShaderParameters Globals(params (string Name, ShaderParamType Type, int Columns, int Offset)[] members)
	{
		ShaderParameters parameters = new();
		List<ConstantBufferParameter> list = [.. members.Select(m => new ConstantBufferParameter(m.Name, m.Type, 1, m.Columns, false, 0, m.Offset))];
		int size = (members.Max(m => m.Offset + m.Columns * 4) + 15) & ~15;
		parameters.ConstantBuffers.Add(new ConstantBuffer("$Globals", size, false, list, []));
		parameters.ConstantBufferBindings.Add(new BufferBinding("$Globals", 0, 0));
		return parameters;
	}
}
