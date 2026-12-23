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
		if (plan.Blocks is not [PlannedBlock block])
		{
			throw new StubException(StubReason.ControlFlow);
		}
		LiftedMethod method = plan.Method;
		List<CilInstruction> instructions = [];
		List<int> emptyCalls = [];
		CilMethodBody body = new();
		LocalAllocator locals = new();
		ValueLocal[] variables = [.. plan.Locals.Select(locals.Add)];
		foreach (ValueLocal variable in variables)
		{
			body.LocalVariables.Add(variable.Variable);
		}
		body.InitializeLocals = variables.Length > 0;
		SharedValues values = new(block.Block);
		BlockTimeline timeline = new(method.Terms, block.Block, values.Leaves.Where(l => l.Kind is TermKind.Load));
		ExpressionBuilder builder = new(model, method, new EmissionRules(model, access, method.Method), timeline, locals);
		foreach (PlannedStatement statement in block.Statements)
		{
			switch (statement)
			{
				case EvaluateStatement evaluation:
					builder.BuildLocal(evaluation.Value, plan.Locals[evaluation.Local]).WriteTo(instructions);
					instructions.Add(variables[evaluation.Local].Store());
					builder.Keep(evaluation.Value, variables[evaluation.Local]);
					break;
				case FillStatement filling:
					builder.Structures.Fill(filling.Value, variables[filling.Local]).WriteTo(instructions);
					builder.Keep(filling.Value, variables[filling.Local]);
					break;
				case EffectStatement { Effects: { } effects } effect:
					int last = timeline.Effects.IndexOf(effects[^1]);
					// Only the stores to the parts of a structure follow each other in one statement.
					StatementRoot root = new(last - int.Max(effects.Reverse().TakeWhile(e => e.Kind is EffectKind.Store).Count() - 1, 0), last);
					builder.BuildEffect(root).WriteTo(instructions);
					if (effect.ResultLocal is int local)
					{
						instructions.Add(variables[local].Store());
						locals.Keep(builder.GetResult(last)!, variables[local]);
					}
					else if (builder.GetResult(last) is not null)
					{
						instructions.Add(new CilInstruction(CilOpCodes.Pop));
					}
					break;
				case EmptyConstructorStatement constructor:
					instructions.Add(new CilInstruction(CilOpCodes.Ldarg_0));
					emptyCalls.Add(instructions.Count);
					instructions.Add(new CilInstruction(CilOpCodes.Call, MemberReferences.GetOperand(constructor.Constructor)));
					break;
			}
		}
		if (block.Block.Exit.Value is not null)
		{
			builder.BuildExit(block.Block.Exit, method.Method.ReturnType).WriteTo(instructions);
		}
		if (block.Block.Exit.Kind is BlockExitKind.Return)
		{
			instructions.Add(new CilInstruction(CilOpCodes.Ret));
		}
		body.Instructions.AddRange(instructions);
		return new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], plan.Variables, [.. emptyCalls], [.. Enumerable.Range(0, instructions.Count).Where(i => instructions[i] is InlinedCall)]));
	}
}
