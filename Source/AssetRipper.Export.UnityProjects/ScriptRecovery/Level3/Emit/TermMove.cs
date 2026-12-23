using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Says in the terms of a new block what a value at the end of another block is.
/// </summary>
/// <remarks>
/// The new block comes right behind the other one, so everything that can still be read there has the same value.
/// </remarks>
internal sealed class TermMove
{
	private readonly TermFactory terms;
	private readonly LiftedBlock block;
	private readonly Term memory;
	private readonly Dictionary<Term, Term>? carried;
	private readonly Dictionary<Term, Term?> moved = [];
	private readonly BlockTimeline timeline;

	/// <param name="terms">The factory of the method.</param>
	/// <param name="block">The other block.</param>
	/// <param name="memory">The memory at the start of the new block.</param>
	/// <param name="carried">
	/// The values that the new block has names for. No other value of the block can be used there. If it is null, the values of the block
	/// stay as they are, which is only good for comparing.
	/// </param>
	public TermMove(TermFactory terms, LiftedBlock block, Term memory, Dictionary<Term, Term>? carried)
	{
		this.terms = terms;
		this.block = block;
		this.memory = memory;
		this.carried = carried;
		timeline = new BlockTimeline(terms, block, []);
	}

	/// <summary>
	/// The value in the terms of the new block, or null if the new block cannot know it.
	/// </summary>
	public Term? Move(Term value)
	{
		if (!moved.TryGetValue(value, out Term? result))
		{
			result = carried?.GetValueOrDefault(value) ?? MoveParts(value);
			moved.Add(value, result);
		}
		return result;
	}

	private Term? MoveParts(Term value)
	{
		switch (value.Kind)
		{
			case TermKind.Symbol or TermKind.Result:
				return carried is null ? value : null;
			case TermKind.Load when !timeline.IsAlive(value, block.Effects.Length):
				return carried is null ? value : null;
			case TermKind.Load:
				return Move(value.Arguments[1]) is { } address ? TermLeaves.Unwrap(terms.Load(memory, address, (ManagedType)value.Tag!)) : null;
		}
		Dictionary<Term, Term> replacements = [];
		foreach (Term operand in TermLeaves.GetOperands(value))
		{
			if (Move(operand) is not { } part)
			{
				return null;
			}
			if (part != operand)
			{
				replacements.TryAdd(operand, part);
			}
		}
		return replacements.Count == 0 ? value : terms.Substitute(value, replacements);
	}
}
