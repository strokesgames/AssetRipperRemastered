using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The instructions of a body with their branch targets as indices.
/// </summary>
/// <remarks>
/// It only reads the body. Labels name an instruction or an offset, and offsets are computed here, because a generated body has none
/// yet.
/// </remarks>
internal sealed class IlCode
{
	private readonly ImmutableArray<ImmutableArray<int>> targets;

	/// <summary>
	/// The body.
	/// </summary>
	public CilMethodBody Body { get; }

	/// <summary>
	/// The instructions in order.
	/// </summary>
	public ImmutableArray<CilInstruction> Instructions { get; }

	/// <exception cref="IlEvaluationException">A label does not name an instruction, or the body has an exception handler.</exception>
	public IlCode(CilMethodBody body)
	{
		if (body.ExceptionHandlers.Count > 0)
		{
			throw IlEvaluationException.Unknown("exception handler");
		}
		Body = body;
		Instructions = [.. body.Instructions];
		if (Instructions.IsEmpty)
		{
			throw IlEvaluationException.Invalid("no instructions");
		}
		Dictionary<CilInstruction, int> indices = new(ReferenceEqualityComparer.Instance);
		Dictionary<int, int> offsets = [];
		int offset = 0;
		for (int i = 0; i < Instructions.Length; i++)
		{
			if (!indices.TryAdd(Instructions[i], i))
			{
				throw IlEvaluationException.Invalid($"instruction {i} occurs twice");
			}
			offsets.Add(offset, i);
			offset += Instructions[i].Size;
		}
		targets = [.. Instructions.Select((instruction, i) => FindTargets(instruction, i, indices, offsets))];
		if (targets.Any(t => t.Any(i => !IsStart(i))))
		{
			throw IlEvaluationException.Invalid("a branch into an instruction with a prefix");
		}
	}

	/// <summary>
	/// The indices of the instructions that a branch can jump to, in the order of its operand. Empty for other instructions.
	/// </summary>
	public ImmutableArray<int> GetTargets(int index)
	{
		return targets[index];
	}

	/// <summary>
	/// The indices of the instructions that can come next. The index after the last instruction means that the body has no end.
	/// </summary>
	public ImmutableArray<int> GetSuccessors(int index)
	{
		return Instructions[index].OpCode.FlowControl switch
		{
			CilFlowControl.Return or CilFlowControl.Throw => [],
			CilFlowControl.Branch => targets[index],
			_ => [.. targets[index], index + 1],
		};
	}

	/// <summary>
	/// Whether an instruction exists and does not belong to a prefix before it.
	/// </summary>
	public bool IsStart(int index)
	{
		return index >= 0 && index < Instructions.Length && (index == 0 || Instructions[index - 1].OpCode.OpCodeType is not CilOpCodeType.Prefix);
	}

	private static ImmutableArray<int> FindTargets(CilInstruction instruction, int index, Dictionary<CilInstruction, int> indices, Dictionary<int, int> offsets)
	{
		switch (instruction.OpCode.OperandType)
		{
			case CilOperandType.InlineBrTarget or CilOperandType.ShortInlineBrTarget:
				return [FindTarget(instruction.Operand as ICilLabel)];
			case CilOperandType.InlineSwitch:
				return instruction.Operand is IEnumerable<ICilLabel> labels ? [.. labels.Select(FindTarget)] : [FindTarget(null)];
			default:
				return [];
		}

		int FindTarget(ICilLabel? label)
		{
			bool isFound = label is CilInstructionLabel { Instruction: { } target }
				? indices.TryGetValue(target, out int result)
				: offsets.TryGetValue(label?.Offset ?? -1, out result);
			return isFound ? result : throw IlEvaluationException.Invalid($"branch {index} has no target");
		}
	}
}
