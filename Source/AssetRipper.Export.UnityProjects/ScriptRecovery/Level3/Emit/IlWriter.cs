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
		CutPoint[] cutPoints = new CutPoint[plan.Blocks.Length];
		ImmutableArray<CilInstructionLabel> labels = [.. plan.Blocks.Select(_ => new CilInstructionLabel())];
		EmissionRules rules = plan.Rules ?? new(model, access, plan.Method.Method);
		ImmutableArray<ValueLocal> variables = [.. plan.Variables.OrderBy(b => b.Variable).Select(b => locals[b.Local])];
		for (int i = 0; i < plan.Order.Length; i++)
		{
			PlannedBlock block = plan.Blocks[plan.Order[i]];
			int start = assembler.Count;
			cutPoints[block.Block.Index] = new CutPoint(block.Block.Index, start, block.Locals);
			assembler.Place(labels[block.Block.Index]);
			new BlockWriter(model, plan.Method, rules, block, locals, variables, labels, assembler, emptyCalls).Write(i + 1 < plan.Order.Length ? plan.Order[i + 1] : null);
			if (assembler.Count == start)
			{
				// Every block needs a place of its own.
				assembler.Add(CilOpCodes.Nop);
			}
		}
		body.Instructions.AddRange(assembler.Instructions);
		return new GeneratedBody(body, new Witness([.. cutPoints], plan.Variables, [.. emptyCalls], [.. Enumerable.Range(0, assembler.Count).Where(i => assembler.Instructions[i] is InlinedCall)]));
	}
}
