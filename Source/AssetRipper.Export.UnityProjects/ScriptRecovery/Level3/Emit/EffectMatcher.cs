using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Follows an expression through the effects of its block and tells whether it does exactly what comes next.
/// </summary>
internal sealed class EffectMatcher
{
	private readonly BlockTimeline timeline;
	private readonly List<Term> firstChecks = [];

	/// <summary>
	/// The position up to which the expression did what the block does. After a mismatch it is the effect that did not match.
	/// </summary>
	public int Position { get; private set; }

	/// <summary>
	/// A load that the expression evaluates where its location no longer holds the value, or null.
	/// </summary>
	public Term? DeadLoad { get; private set; }

	/// <summary>
	/// A reference that the expression checks for null although the block does not, or null.
	/// </summary>
	public Term? ExtraCheck { get; private set; }

	/// <summary>
	/// An exception that the expression can throw although the block cannot, or null.
	/// </summary>
	public Guard? ExtraGuard { get; private set; }

	/// <summary>
	/// The references that the expression checks for null before the block does anything else, also those that cannot be null here.
	/// </summary>
	public IReadOnlyList<Term> FirstChecks => firstChecks;

	/// <summary>
	/// Starts behind a statement.
	/// </summary>
	/// <param name="timeline">The effects.</param>
	/// <param name="position">The number of the first effect that no earlier statement causes.</param>
	public EffectMatcher(BlockTimeline timeline, int position)
	{
		this.timeline = timeline;
		Position = position;
	}

	/// <summary>
	/// Follows an expression.
	/// </summary>
	/// <returns>Whether it causes the effects from the position on, in order and nothing else, and reads only living values.</returns>
	public bool Match(IlExpression expression)
	{
		foreach (IlExpression operand in expression.Operands)
		{
			if (!Match(operand))
			{
				return false;
			}
		}
		return MatchCheck(expression.Checked)
			&& expression.Guards.All(MatchGuard)
			&& MatchInitialization(expression.Initialized)
			&& expression.Loads.All(MatchLoad)
			&& expression.Effects.All(MatchEffect)
			&& MatchChoices(expression);
	}

	/// <remarks>
	/// Only one of the two values is computed, so neither may do anything.
	/// </remarks>
	private bool MatchChoices(IlExpression expression)
	{
		int position = Position;
		int checks = firstChecks.Count;
		bool isMatch = expression.Choices.All(c => Match(c) && Position == position);
		firstChecks.RemoveRange(checks, firstChecks.Count - checks);
		return isMatch;
	}

	private bool MatchCheck(Term? reference)
	{
		if (reference is not null && timeline.Effects.Take(Position).All(e => e.Kind is EffectKind.NullCheck))
		{
			firstChecks.Add(reference);
		}
		if (reference is null || timeline.IsNonNull(reference, Position))
		{
			return true;
		}
		if (Next is { Kind: EffectKind.NullCheck } effect && (effect.Arguments[0] == reference || ConditionFacts.FindTested(effect.Arguments[0]) == reference))
		{
			Position++;
			return true;
		}
		ExtraCheck = reference;
		return false;
	}

	private bool MatchGuard(Guard guard)
	{
		Term failure = guard.GetFailure(timeline.Terms, timeline, Position);
		if (timeline.IsRefuted(failure, Position))
		{
			return true;
		}
		if (Next is { Kind: EffectKind.ThrowIf } effect && effect.Arguments[0] == failure && effect.Exception == guard.Exception)
		{
			Position++;
			return true;
		}
		ExtraGuard = guard;
		return false;
	}

	/// <remarks>
	/// If the block does not initialize the class at any later point, the machine code had a reason that is not visible here. Unity
	/// marks some types, such as <c>Vector3</c>, whose static constructors run before all other code. The checker decides whether it
	/// is right.
	/// </remarks>
	private bool MatchInitialization(ManagedType? type)
	{
		if (type is null || timeline.GetInitialization(type) is not { } since || since <= Position || timeline.Effects[since - 1].Kind is not EffectKind.ClassInitialization)
		{
			return true;
		}
		return since == Position + 1 && MatchEffect(timeline.Effects[Position]);
	}

	private bool MatchLoad(Term load)
	{
		if (timeline.IsAlive(load, Position))
		{
			return true;
		}
		DeadLoad = load;
		return false;
	}

	private bool MatchEffect(Effect effect)
	{
		if (Next != effect)
		{
			return false;
		}
		Position++;
		return true;
	}

	private Effect? Next => Position < timeline.End ? timeline.Effects[Position] : null;
}
