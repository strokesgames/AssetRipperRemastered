using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Writes the statements of a plan one after the other.
/// </summary>
/// <remarks>
/// It builds the same expressions as the planner, because it sees the same effects and, at each statement, the same locals.
/// </remarks>
internal sealed class IlWriter : IBodyWriter
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;

	public IlWriter(ManagedModel model, IAccessRules access)
	{
		this.model = model;
		this.access = access;
	}

	/// <inheritdoc/>
	public GeneratedBody Write(BodyPlan plan)
	{
		CilMethodBody body = new();
		LocalAllocator allocator = new();
		ImmutableArray<ValueLocal> locals = [.. plan.Locals.Select(allocator.Add)];
		foreach (ValueLocal local in locals)
		{
			body.LocalVariables.Add(local.Variable);
		}
		body.InitializeLocals = locals.Length > 0;
		IlAssembler assembler = new();
		List<int> emptyCalls = [];
		int[] starts = new int[plan.Blocks.Length];
		ImmutableArray<CilInstructionLabel> labels = [.. plan.Blocks.Select(_ => new CilInstructionLabel())];
		EmissionRules rules = plan.Rules ?? new(model, access, plan.Method.Method);
		ImmutableArray<ValueLocal?> variables = [.. plan.Method.Variables.Select(v => plan.Variables.FirstOrDefault(b => b.Variable == v.Index) is { } binding ? locals[binding.Local] : null)];
		HashSet<int> empty = [];
		for (int i = 0; i < plan.Order.Length; i++)
		{
			PlannedBlock block = plan.Blocks[plan.Order[i]];
			starts[block.Block.Index] = assembler.Count;
			assembler.Place(labels[block.Block.Index]);
			new BlockWriter(model, plan.Method, rules, block, locals, variables, labels, assembler, emptyCalls, t => locals[plan.Defaults![t]], plan.Handlers).Write(i + 1 < plan.Order.Length ? plan.Order[i + 1] : null);
			if (assembler.Count == starts[block.Block.Index])
			{
				// A place can only stand for two blocks if the IL does not come back to it while the machine code is in the other one.
				if (block.Block.Index > 0 && block.Block.Effects.IsEmpty)
				{
					empty.Add(block.Block.Index);
				}
				else if (!block.Block.Effects.IsEmpty || plan.Blocks.Any(b => b != block && b.Block.Exit.Edges.Any(e => e.Target == plan.Order[i + 1])))
				{
					assembler.Add(CilOpCodes.Nop);
				}
			}
		}
		body.Instructions.AddRange(assembler.Instructions);
		HandlerWriter? handlers = plan.Handlers is null ? null : new HandlerWriter(plan.Handlers, plan.Order, starts, assembler.Count);
		handlers?.AddTable(body);
		IEnumerable<CutPoint> cutPoints = plan.Claims.Where(c => !empty.Contains(c.Block))
			.Select(c => new CutPoint(c.Block, starts[c.Place], c.Locals) { Handlers = handlers?.GetOpenHandlers(c.Place) ?? [] })
			.Concat(handlers?.GetArrivals(plan.Blocks, plan.Method.Terms, assembler.Count) ?? []);
		return new GeneratedBody(body, new Witness([.. cutPoints], plan.Variables, [.. emptyCalls], [.. Enumerable.Range(0, assembler.Count).Where(i => assembler.Instructions[i] is InlinedCall)], [.. GetFrames(assembler.Instructions)]), plan.HasChangedLoops);
	}

	private static IEnumerable<InlinedFrames> GetFrames(IReadOnlyList<CilInstruction> instructions)
	{
		for (int i = 0; i < instructions.Count; i++)
		{
			if (instructions[i] is InlinedCall { Frames.IsEmpty: false } call)
			{
				yield return new InlinedFrames(i, call.Frames);
			}
		}
	}
}
