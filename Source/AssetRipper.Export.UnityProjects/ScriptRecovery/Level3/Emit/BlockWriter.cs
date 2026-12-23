using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes the statements of one block and the branches behind them.
/// </summary>
internal sealed class BlockWriter
{
	private readonly PlannedBlock block;
	private readonly ManagedType returnType;
	private readonly ImmutableArray<ValueLocal> locals;
	private readonly ImmutableArray<CilInstructionLabel> labels;
	private readonly IlAssembler assembler;
	private readonly List<int> emptyCalls;
	private readonly BlockTimeline timeline;
	private readonly ExpressionBuilder builder;

	/// <summary>
	/// Prepares to write a block.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method.</param>
	/// <param name="rules">The rules for the method.</param>
	/// <param name="block">The plan of the block.</param>
	/// <param name="locals">The locals of the method.</param>
	/// <param name="variables">Those that are variables of the native frame, by the number of the variable.</param>
	/// <param name="labels">Where each block of the method starts.</param>
	/// <param name="assembler">Gets the instructions.</param>
	/// <param name="emptyCalls">Gets the indices of the calls that the machine code does not have.</param>
	public BlockWriter(ManagedModel model, LiftedMethod method, EmissionRules rules, PlannedBlock block, ImmutableArray<ValueLocal> locals, ImmutableArray<ValueLocal> variables, ImmutableArray<CilInstructionLabel> labels, IlAssembler assembler, List<int> emptyCalls)
	{
		this.block = block;
		this.locals = locals;
		this.labels = labels;
		this.assembler = assembler;
		this.emptyCalls = emptyCalls;
		returnType = method.Method.ReturnType;
		SharedValues values = new(block.Block, [.. block.Moves.SelectMany(m => m).Select(m => m.Value)]);
		timeline = new BlockTimeline(method.Terms, block.Block, values.Leaves.Where(l => l.Kind is TermKind.Load));
		builder = new ExpressionBuilder(model, method, rules, timeline, variables);
		foreach (LocalBinding binding in block.Locals)
		{
			// A single bit is widened in the binding, but the values of the block use the bit.
			Term parameter = binding.Value.Kind is TermKind.ZeroExtend ? binding.Value.Arguments[0] : binding.Value;
			builder.Keep(parameter, locals[binding.Local]);
		}
	}

	/// <summary>
	/// Writes everything.
	/// </summary>
	/// <param name="next">The number of the block that is written behind this one, or null.</param>
	public void Write(int? next)
	{
		foreach (PlannedStatement statement in block.Statements)
		{
			Write(statement);
		}
		BlockExit exit = block.Block.Exit;
		switch (exit.Kind)
		{
			case BlockExitKind.Return:
				if (exit.Value is not null)
				{
					builder.BuildExit(exit, returnType).WriteTo(assembler);
				}
				assembler.Add(CilOpCodes.Ret);
				break;
			case BlockExitKind.Throw:
				builder.BuildExit(exit, returnType).WriteTo(assembler);
				break;
			case BlockExitKind.Jump:
				WriteEdge(0, next);
				break;
			case BlockExitKind.Branch:
				WriteBranch(exit, next);
				break;
			case BlockExitKind.Switch:
				WriteSwitch(exit, next);
				break;
			default:
				throw new StubException(StubReason.ControlFlow);
		}
	}

	private void Write(PlannedStatement statement)
	{
		switch (statement)
		{
			case EvaluateStatement evaluation:
				ValueLocal target = locals[evaluation.Local];
				builder.BuildLocal(evaluation.Value, target.Type).WriteTo(assembler);
				assembler.Add(target.Store());
				builder.Keep(evaluation.Value, target);
				break;
			case FillStatement filling:
				builder.Structures.Fill(filling.Value, locals[filling.Local]).WriteTo(assembler);
				builder.Keep(filling.Value, locals[filling.Local]);
				break;
			case EffectStatement { Effects: { } effects } effect:
				int last = timeline.Effects.IndexOf(effects[^1]);
				// Only the stores to the parts of a structure follow each other in one statement.
				StatementRoot root = new(last - int.Max(effects.Reverse().TakeWhile(e => e.Kind is EffectKind.Store).Count() - 1, 0), last);
				builder.BuildEffect(root).WriteTo(assembler);
				if (effect.ResultLocal is int local)
				{
					assembler.Add(locals[local].Store());
					builder.Keep(builder.GetResult(last)!, locals[local]);
				}
				else if (builder.GetResult(last) is not null)
				{
					assembler.Add(CilOpCodes.Pop);
				}
				break;
			case EmptyConstructorStatement constructor:
				assembler.Add(CilOpCodes.Ldarg_0);
				emptyCalls.Add(assembler.Count);
				assembler.Add(new CilInstruction(CilOpCodes.Call, MemberReferences.GetOperand(constructor.Constructor)));
				break;
		}
	}

	/// <summary>
	/// Writes a branch in such a way that one of the two next blocks can follow without a jump.
	/// </summary>
	private void WriteBranch(BlockExit exit, int? next)
	{
		builder.BuildDecision(exit.Value!, out bool isNegated).WriteTo(assembler);
		int first = 0;
		int second = 1;
		// The first way is written right behind the branch, so it is the one with statements, or the one whose block comes next. If both
		// have statements, the block that comes next follows those of the second way.
		bool isSwapped = block.Moves[0].IsEmpty
			? !block.Moves[1].IsEmpty || exit.Edges[1].Target == next
			: !block.Moves[1].IsEmpty && exit.Edges[0].Target == next;
		if (isSwapped)
		{
			(first, second) = (second, first);
		}
		CilInstructionLabel otherwise = block.Moves[second].IsEmpty ? labels[exit.Edges[second].Target] : new CilInstructionLabel();
		assembler.Add(first == 0 != isNegated ? CilOpCodes.Brfalse : CilOpCodes.Brtrue, otherwise);
		if (block.Moves[second].IsEmpty)
		{
			WriteEdge(first, next);
			return;
		}
		WriteEdge(first, null);
		assembler.Place(otherwise);
		WriteEdge(second, next);
	}

	private void WriteSwitch(BlockExit exit, int? next)
	{
		builder.BuildSwitchValue(exit.Value!).WriteTo(assembler);
		int last = exit.Edges.Length - 1;
		ImmutableArray<CilInstructionLabel> targets = [.. exit.Edges.Take(last).Select((e, i) => block.Moves[i].IsEmpty ? labels[e.Target] : new CilInstructionLabel())];
		assembler.AddSwitch(targets);
		bool isLast = block.Moves.Take(last).All(m => m.IsEmpty);
		WriteEdge(last, isLast ? next : null);
		for (int i = 0; i < last; i++)
		{
			if (!block.Moves[i].IsEmpty)
			{
				assembler.Place(targets[i]);
				WriteEdge(i, null);
			}
		}
	}

	/// <summary>
	/// Writes the statements for one way out of the block, and a jump unless the next block follows anyway.
	/// </summary>
	private void WriteEdge(int edge, int? next)
	{
		LocalValues before = builder.Locals;
		builder.Locals = new LocalValues(before);
		foreach (LocalStatement move in block.Moves[edge])
		{
			Write(move);
		}
		builder.Locals = before;
		int target = block.Block.Exit.Edges[edge].Target;
		if (target != next)
		{
			assembler.Add(CilOpCodes.Br, labels[target]);
		}
	}
}
