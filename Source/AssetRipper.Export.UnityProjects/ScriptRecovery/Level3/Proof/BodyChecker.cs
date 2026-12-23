using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Accepts a generated body only if it certainly does the same as the machine code.
/// </summary>
/// <remarks>
/// There is one checker per game, and it can be used by several threads at once. <see cref="BodyProof"/> does the work.
/// </remarks>
internal sealed class BodyChecker : IBodyChecker
{
	private readonly ManagedModel model;
	private readonly ITypeLayout layout;
	private readonly IAccessRules accessRules;
	private readonly ICalleeSummaries summaries;
	private readonly InliningOrder order;

	/// <param name="model">The types and members of the game.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="accessRules">Which members C# code may name.</param>
	/// <param name="summaries">Which methods do nothing. The checker asks itself and does not trust the generator.</param>
	public BodyChecker(ManagedModel model, ITypeLayout layout, IAccessRules accessRules, ICalleeSummaries summaries)
	{
		this.model = model;
		this.layout = layout;
		this.accessRules = accessRules;
		this.summaries = summaries;
		order = new InliningOrder(accessRules, summaries);
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The witness of a generated body says which calls the machine code does not have. For a body without a witness, the calls of the
	/// accessors of auto-properties are first taken as calls. If the machine code does not have them, the code of the accessors takes
	/// their place.
	/// </remarks>
	public CheckResult Check(LiftedMethod method, GeneratedBody body)
	{
		return Check(method, body, order);
	}

	private CheckResult Check(LiftedMethod method, GeneratedBody body, InliningOrder? order)
	{
		method = DeadFrameStores.Remove(method, body.Witness.Frames.SelectMany(f => f.Frames).SelectMany(f => f.Variables).ToHashSet());
		CheckResult result = Check(method, body, order, false);
		if (result.IsAccepted || !body.Witness.InlinedCalls.IsEmpty || !body.Body.Instructions.Any(i => i.Operand is IMethodDescriptor { Name: { } name } && IsAccessorName(name)))
		{
			return result;
		}
		CheckResult expanded = Check(method, body, order, true);
		return expanded.IsAccepted ? expanded : result;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// The witness only fits the other instance as long as its code has the same shape. If it does not, two things are tried. Without loops,
	/// the proof can do without the places between the start and the end. And the native compiler can have put other methods into the code
	/// of the other instance. Such a call cannot be part of a circle of restored calls (see <see cref="InliningOrder"/>): the machine code
	/// that the body was made from has it, or <see cref="Check(LiftedMethod, GeneratedBody)"/> has looked at it.
	/// </remarks>
	public CheckResult CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body)
	{
		CheckResult? last = null;
		ImmutableArray<int> missing = [.. FindMissingCalls(instance, body.Body).Except(body.Witness.EmptyCalls)];
		foreach (Witness? witness in (Witness?[])[InstanceWitness.Transfer(body.Witness, original, instance), body.Witness.CutPoints.Length == 1 ? null : InstanceWitness.WithoutCutPoints(body.Witness)])
		{
			foreach (ImmutableArray<int> inlined in (ImmutableArray<int>[])[body.Witness.InlinedCalls, missing])
			{
				if (witness is null || (inlined != body.Witness.InlinedCalls && inlined.SequenceEqual(body.Witness.InlinedCalls)))
				{
					continue;
				}
				CheckResult result = Check(instance, new GeneratedBody(body.Body, new Witness(witness.CutPoints, witness.Variables, witness.EmptyCalls, inlined, [.. body.Witness.Frames.Where(f => inlined.Contains(f.Instruction))])), null);
				if (result.IsAccepted || result.Obligation is ProofObligation.AccessibleMembers)
				{
					// The names come last, so everything else is shown, and they have been checked with the parameters of the method.
					return CheckResult.Accepted;
				}
				last = result;
			}
		}
		return last ?? CheckResult.Rejected(ProofObligation.WitnessShape, "other blocks");
	}

	/// <summary>
	/// The indices of the calls in a body whose callee the machine code does not call.
	/// </summary>
	private IEnumerable<int> FindMissingCalls(LiftedMethod method, CilMethodBody body)
	{
		HashSet<ManagedMethod> called = [.. method.Blocks.SelectMany(b => b.Effects).Select(e => e.Method).OfType<ManagedMethod>()];
		for (int i = 0; i < body.Instructions.Count; i++)
		{
			if (body.Instructions[i] is { OpCode.Code: CilCode.Call or CilCode.Callvirt or CilCode.Newobj, Operand: IMethodDescriptor callee } && !called.Contains(model.GetManagedMethod(callee, method.Method)))
			{
				yield return i;
			}
		}
	}

	private static bool IsAccessorName(string name)
	{
		return name.Contains("get_", StringComparison.Ordinal) || name.Contains("set_", StringComparison.Ordinal);
	}

	private CheckResult Check(LiftedMethod method, GeneratedBody body, InliningOrder? order, bool expandsAccessors)
	{
		try
		{
			return new BodyProof(model, layout, accessRules, summaries, order, method, body, expandsAccessors).Run();
		}
		catch (IlEvaluationException exception)
		{
			return CheckResult.Rejected(exception.Obligation, exception.Message);
		}
	}
}
