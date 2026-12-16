using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for merging the component copies of control point rows into vector moves.
/// </summary>
internal class DxilControlPointMoveTests
{
	[Test]
	public async Task CopiesOfOneControlPointRowAreMerged()
	{
		List<UsilInstruction> instructions =
		[
			Move(0, ControlPoint(2, 0, UsilOperandType.OutputControlPointID)),
			Move(1, ControlPoint(2, 1, UsilOperandType.OutputControlPointID)),
			Move(2, ControlPoint(2, 2, UsilOperandType.OutputControlPointID)),
		];

		DxilToUsil.MergeMoves(instructions);

		using (Assert.Multiple())
		{
			await Assert.That(instructions.Count).IsEqualTo(1);
			await Assert.That(instructions[0].DestOperand!.Mask).IsEquivalentTo(new[] { 0, 1, 2 });
			await Assert.That(instructions[0].SrcOperands[0].Mask).IsEquivalentTo(new[] { 0, 1, 2 });
			await Assert.That(instructions[0].SrcOperands[0].ArrayRelative?.OperandType).IsEqualTo(UsilOperandType.OutputControlPointID);
		}
	}

	[Test]
	public async Task CopiesOfDifferentVerticesAreNotMerged()
	{
		// The same register of another vertex is another row.
		List<UsilInstruction> instructions =
		[
			Move(0, ControlPoint(2, 0, null, 0)),
			Move(1, ControlPoint(2, 1, null, 1)),
			Move(2, ControlPoint(2, 2, UsilOperandType.OutputControlPointID)),
		];

		DxilToUsil.MergeMoves(instructions);

		await Assert.That(instructions.Count).IsEqualTo(3);
	}

	[Test]
	public async Task CopiesWithAComputedVertexIndexAreNotMerged()
	{
		// A computed index is a register component that could change between the reads, so the rows are not known to match.
		UsilOperand first = ControlPoint(2, 0, null);
		first.ArrayRelative = Temp(5, 0);
		UsilOperand second = ControlPoint(2, 1, null);
		second.ArrayRelative = Temp(5, 0);
		List<UsilInstruction> instructions = [Move(0, first), Move(1, second)];

		DxilToUsil.MergeMoves(instructions);

		await Assert.That(instructions.Count).IsEqualTo(2);
	}

	private static UsilOperand ControlPoint(int register, int component, UsilOperandType? relative, int vertex = 0)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.InputControlPointRegister;
		operand.RegisterIndex = register;
		operand.ArrayIndex = vertex;
		operand.Mask = [component];
		if (relative is { } type)
		{
			UsilOperand index = new();
			index.OperandType = type;
			index.Mask = [0];
			index.ValueKind = UsilValueKind.UInt;
			operand.ArrayRelative = index;
		}
		return operand;
	}

	private static UsilOperand Temp(int register, int component)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.TempRegister;
		operand.RegisterIndex = register;
		operand.Mask = [component];
		return operand;
	}

	private static UsilInstruction Move(int destinationComponent, UsilOperand source)
	{
		UsilInstruction move = new();
		move.InstructionType = UsilInstructionType.Move;
		UsilOperand destination = new();
		destination.OperandType = UsilOperandType.OutputRegister;
		destination.RegisterIndex = 0;
		destination.Mask = [destinationComponent];
		move.DestOperand = destination;
		move.SrcOperands.Add(source);
		return move;
	}
}
