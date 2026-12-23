using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// The structure that a constructor makes from its arguments.
/// </summary>
/// <param name="Callee">What the constructor does.</param>
/// <param name="Arguments">The arguments. The terms belong to a factory of their own.</param>
/// <param name="Parts">The parts of the structure in terms of the arguments.</param>
internal sealed record ConstructorRecipe(CalleeMeaning Callee, ImmutableArray<Term> Arguments, ImmutableArray<Term> Parts)
{
	/// <summary>
	/// The constructor.
	/// </summary>
	public ManagedMethod Constructor => Callee.Method.Method;

	/// <summary>
	/// Finds out what a constructor of a structure does.
	/// </summary>
	/// <returns>The parts, or null if it does more than filling the structure.</returns>
	public static ConstructorRecipe? Create(ICalleeSummaries summaries, ManagedMethod constructor)
	{
		if (summaries.FindMeaning(constructor) is not { Method.Types: { } types } callee)
		{
			return null;
		}
		TermFactory terms = new(callee.Method.Terms.Limits);
		EffectRecorder recorder = new(terms, 0, [], EntryFacts.GetInitializedClasses(constructor));
		try
		{
			ImmutableArray<LayoutLeaf> leaves = types.GetLeaves(constructor.Owner) ?? [];
			StructurePlace place = StructurePlace.Create(terms, types, constructor.Owner, null);
			ImmutableArray<Term> arguments = [.. constructor.ArgumentTypes.Select((t, i) => terms.Argument(i, t))];
			CalleeReplay replay = new(summaries, ImmutableHashSet<ManagedMethod>.Empty, types, terms, recorder, new PathConditions(terms), c => throw new StubException(StubReason.ControlFlow));
			bool isPlain = replay.Run(callee, arguments, new Dictionary<int, StructurePlace> { [0] = place }, t => false, out _) is BlockExitKind.Return && recorder.Effects.Count == 0;
			return isPlain ? new ConstructorRecipe(callee, arguments, [.. leaves.Select(l => place.Load(l.Path)!)]) : null;
		}
		catch (StubException)
		{
			return null;
		}
	}

	/// <summary>
	/// The arguments with which the constructor makes a structure.
	/// </summary>
	/// <param name="terms">The factory of the caller.</param>
	/// <param name="structure">The structure.</param>
	/// <param name="types">The parts of structures.</param>
	/// <returns>The arguments without the object, or null.</returns>
	public ImmutableArray<Term>? FindArguments(TermFactory terms, Term structure, ITypeLayout types)
	{
		if (types.GetLeaves(Constructor.Owner) is not { } leaves)
		{
			return null;
		}
		ImmutableArray<Term> values = [.. leaves.Select((l, i) => terms.Member(structure, i, l.Type))];
		ArgumentFinder finder = new(terms, Callee);
		finder.Set(0, structure);
		for (int i = 0; i < values.Length; i++)
		{
			finder.Compare(Parts[i], values[i]);
		}
		if (!finder.IsComplete)
		{
			return null;
		}
		ImmutableArray<Term> arguments = finder.Arguments;
		TermTransfer transfer = new(terms);
		for (int i = 1; i < arguments.Length; i++)
		{
			if (Arguments[i].Width != arguments[i].Width)
			{
				// The constructor gets the address of a structure, and only the structure is known.
				return null;
			}
			transfer.Set(Arguments[i], arguments[i]);
		}
		try
		{
			return Parts.Select(transfer.Get).SequenceEqual(values) ? arguments.RemoveAt(0) : null;
		}
		catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
		{
			// The constructor reads something from memory.
			return null;
		}
	}
}
