using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Says of the machine code of one instance of a generic method what a witness says of another one.
/// </summary>
/// <remarks>
/// The compiler divides the code of similar instances into the same blocks, so the parameters of a block stand for each other. If that is
/// not so, the proof fails, because the witness is only a claim.
/// </remarks>
internal static class InstanceWitness
{
	/// <summary>
	/// The same witness, but only about the start of the method.
	/// </summary>
	public static Witness WithoutCutPoints(Witness witness)
	{
		return new Witness([witness.CutPoints[0]], witness.Variables, witness.EmptyCalls, witness.InlinedCalls);
	}

	/// <summary>
	/// Writes a witness in the terms of another instance.
	/// </summary>
	/// <param name="witness">The witness.</param>
	/// <param name="from">The instance that it is about.</param>
	/// <param name="to">The other instance.</param>
	/// <returns>The witness, or null if the blocks do not fit together.</returns>
	public static Witness? Transfer(Witness witness, LiftedMethod from, LiftedMethod to)
	{
		if (witness.CutPoints is [{ Locals.IsEmpty: true }])
		{
			// Nothing in it is a term.
			return witness;
		}
		if (from.Blocks.Length != to.Blocks.Length)
		{
			return null;
		}
		TermTransfer terms = new(to.Terms);
		// A value of a generic parameter can be a reference here and a structure there. Nothing but the value itself has a counterpart then.
		Dictionary<Term, Term> others = [];
		for (int i = 0; i < from.Method.ArgumentTypes.Length; i++)
		{
			Set(from.Terms.Argument(i, from.Method.ArgumentTypes[i]), to.Terms.Argument(i, to.Method.ArgumentTypes[i]));
		}
		foreach ((LiftedBlock block, LiftedBlock other) in from.Blocks.Zip(to.Blocks))
		{
			if (block.Parameters.Length != other.Parameters.Length || block.Parameters.Zip(other.Parameters).Any(p => p.First.Width != p.Second.Width && p.First.Type?.Parameter is null))
			{
				return null;
			}
			foreach ((Term parameter, Term otherParameter) in block.Parameters.Zip(other.Parameters))
			{
				Set(parameter, otherParameter);
			}
		}
		try
		{
			ImmutableArray<CutPoint> cutPoints = [.. witness.CutPoints.Select(c => c with { Locals = [.. c.Locals.Select(l => l with { Value = others.TryGetValue(l.Value, out Term? value) ? value : terms.Get(l.Value) })] })];
			return new Witness(cutPoints, witness.Variables, witness.EmptyCalls, witness.InlinedCalls);
		}
		catch (StubException)
		{
			return null;
		}

		void Set(Term original, Term value)
		{
			if (original.Width == value.Width)
			{
				terms.Set(original, value);
			}
			else
			{
				others[original] = value;
			}
		}
	}
}
