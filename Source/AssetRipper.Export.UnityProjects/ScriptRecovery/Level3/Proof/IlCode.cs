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
	/// The <c>try</c> blocks.
	/// </summary>
	public IlRegions Regions { get; }

	/// <summary>
	/// The instructions in order.
	/// </summary>
	public ImmutableArray<CilInstruction> Instructions { get; }

	/// <param name="body">The body.</param>
	/// <param name="allowsHandlers">Whether whoever evaluates the body knows what to do with exceptions.</param>
	/// <exception cref="IlEvaluationException">A label does not name an instruction, or the body has an exception handler that is not allowed.</exception>
	public IlCode(CilMethodBody body, bool allowsHandlers = false)
	{
		if (body.ExceptionHandlers.Count > 0 && !allowsHandlers)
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
		offsets.Add(offset, Instructions.Length);
		Regions = new IlRegions(body, l => FindIndex(l, indices, offsets) ?? throw IlEvaluationException.Invalid("a block without an end"));
		CheckControl();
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
			CilFlowControl.Return when Instructions[index].OpCode.Code is CilCode.Endfinally => GetTargetsBehind(index),
			CilFlowControl.Return or CilFlowControl.Throw => [],
			CilFlowControl.Branch => Instructions[index].OpCode.Code is CilCode.Leave or CilCode.Leave_S ? [GetNext(Regions.GetPlace(index), targets[index][0])] : targets[index],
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

	/// <summary>
	/// The instructions that can come after a <c>finally</c> block: the next such block or the target of each <c>leave</c> that runs it.
	/// </summary>
	private ImmutableArray<int> GetTargetsBehind(int index)
	{
		if (Regions.GetPlace(index) is not [.., { IsBlock: false } part])
		{
			return [];
		}
		SortedSet<int> result = [];
		for (int i = 0; i < Instructions.Length; i++)
		{
			if (Instructions[i].OpCode.Code is CilCode.Leave or CilCode.Leave_S && Regions.GetPlace(i).Contains(new IlPart(part.Region, IlPart.Block))
				&& !Regions.GetPlace(targets[i][0]).Contains(new IlPart(part.Region, IlPart.Block)))
			{
				result.Add(GetNext(Regions.GetOuterPlace(part.Region), targets[i][0]));
			}
		}
		return [.. result];
	}

	/// <summary>
	/// The instruction that runs next on the way from a place to a target: that of the first <c>finally</c> block between them, or the target.
	/// </summary>
	private int GetNext(ImmutableArray<IlPart> place, int target)
	{
		int common = IlRegions.GetCommonLength(place, Regions.GetPlace(target));
		for (int i = place.Length - 1; i >= common; i--)
		{
			if (place[i].IsBlock && Regions.All[place[i].Region].Clauses is [{ Kind: IlClauseKind.Finally } clause])
			{
				return clause.Start;
			}
		}
		return target;
	}

	/// <summary>
	/// Checks that control enters and leaves the <c>try</c> blocks and the handlers only in the ways that IL allows.
	/// </summary>
	private void CheckControl()
	{
		if (Regions.All.IsEmpty)
		{
			return;
		}
		if (Regions.All.Any(r => !IsStart(r.Start) || r.Clauses.Any(c => !IsStart(c.Start))))
		{
			throw IlEvaluationException.Invalid("a block that starts behind a prefix");
		}
		for (int i = 0; i < Instructions.Length; i++)
		{
			CilCode code = Instructions[i].OpCode.Code;
			bool isLeave = code is CilCode.Leave or CilCode.Leave_S;
			if (code is CilCode.Ret && Regions.GetPlace(i).Length > 0)
			{
				throw IlEvaluationException.Invalid("ret in a block or a handler");
			}
			foreach (int next in Instructions[i].OpCode.FlowControl is CilFlowControl.Return or CilFlowControl.Throw ? [] : isLeave ? targets[i] : GetSuccessors(i))
			{
				if (Regions.FindProblem(i, next, isLeave) is { } problem)
				{
					throw IlEvaluationException.Invalid(problem);
				}
			}
		}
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
			return FindIndex(label, indices, offsets) ?? throw IlEvaluationException.Invalid($"branch {index} has no target");
		}
	}

	private static int? FindIndex(ICilLabel? label, Dictionary<CilInstruction, int> indices, Dictionary<int, int> offsets)
	{
		bool isFound = label is CilInstructionLabel { Instruction: { } target }
			? indices.TryGetValue(target, out int result)
			: offsets.TryGetValue(label is null or CilInstructionLabel ? -1 : label.Offset, out result);
		return isFound ? result : null;
	}
}
