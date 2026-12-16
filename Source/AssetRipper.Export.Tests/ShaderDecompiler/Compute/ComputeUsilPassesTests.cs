using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Fixers;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Tests for the passes over converted kernels: the loop exits of structured control flow and the shared <c>$Globals</c>
/// layout of kernels whose compiler laid it out for each kernel alone.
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
