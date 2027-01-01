using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// A body that runs along one path and can stop after some rounds of its loops.
/// </summary>
/// <remarks>
/// If an effect throws, everything behind it did not happen. So the body starts again with the effects before that one, and goes on in the
/// handler with the values that the locals had there.
/// </remarks>
internal sealed class BodyRun
{
	/// <summary>
	/// The number of the first block that an exception seems to come from. No body has that many.
	/// </summary>
	private const int FirstThrow = 1000000;

	private const int MaximumThrows = 40;

	private readonly Func<CallExpansion, IReadOnlyList<Term>, BodyRunPart> createPart;
	private readonly HashSet<int> loopStarts = [];
	private readonly List<Effect> before = [];
	private readonly List<Term> exceptions = [];
	private BodyRunPart part;
	private IlState state;
	private int repeated;
	private int rounds;
	private int seen;
	private int throwing;

	/// <summary>
	/// The effects and the memory at this point. It does not have the effects that have thrown an exception, except for calls.
	/// </summary>
	public EffectRecorder Recorder => part.Recorder;

	/// <summary>
	/// What the body has done so far.
	/// </summary>
	public IReadOnlyList<Effect> Effects => [.. before, .. Recorder.Effects.Skip(repeated)];

	/// <summary>
	/// The effects that have thrown an exception.
	/// </summary>
	public HashSet<Effect> Thrown { get; } = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The calls that were replaced by code.
	/// </summary>
	public CallExpansion Expansion { get; }

	/// <summary>
	/// How the body has ended, or null if it still runs.
	/// </summary>
	public IlExit? Exit { get; private set; }

	/// <param name="expansion">Replaces calls by code.</param>
	/// <param name="createPart">Creates what evaluates the body, from the exceptions that there are. It is called again for each exception.</param>
	/// <param name="createState">Creates the start of the body.</param>
	public BodyRun(CallExpansion expansion, Func<CallExpansion, IReadOnlyList<Term>, BodyRunPart> createPart, Func<IlState> createState)
	{
		this.createPart = createPart;
		Expansion = expansion;
		part = createPart(expansion, []);
		state = createState();
		for (int i = 0; i < state.Code.Instructions.Length; i++)
		{
			// Every loop has at least one jump backwards.
			loopStarts.UnionWith(state.Code.GetTargets(i).Where(t => t <= i));
		}
	}

	/// <summary>
	/// Runs until the body ends or has come to the start of a loop a number of times, counted from the start of the body.
	/// </summary>
	public void Continue(int maximumRounds)
	{
		while (Exit is null && rounds < maximumRounds)
		{
			IlExit exit = part.Evaluator.Run(state, loopStarts);
			if (exit.Kind is IlExitKind.CutPoint)
			{
				if (state.StackDepth > 0)
				{
					// Compilers never do that, and the stack would grow in every round.
					throw IlEvaluationException.Unknown("a loop that starts with values on the stack");
				}
				rounds++;
			}
			else
			{
				Exit = exit;
			}
		}
	}

	/// <summary>
	/// Does the same, and lets some of the effects throw.
	/// </summary>
	/// <param name="maximumRounds">The number of rounds.</param>
	/// <param name="decide">Whether an effect throws. It gets the effect and its number among those that can.</param>
	public void Continue(int maximumRounds, Func<Effect, int, bool> decide)
	{
		while (true)
		{
			Continue(maximumRounds);
			IReadOnlyList<Effect> effects = Recorder.Effects;
			int found = -1;
			for (; seen < effects.Count && found < 0; seen++)
			{
				if (effects[seen].CanThrow && decide(effects[seen], throwing++))
				{
					found = seen;
				}
			}
			if (found >= 0)
			{
				// It has the number of the exceptions before it. How many effects could have thrown one can be different in two bodies that do the same.
				Term exception = CaughtException.Create(part.Terms, part.Model, FirstThrow + exceptions.Count);
				exceptions.Add(exception);
				Throw(effects[found], found, (IlExceptionWay?)effects[found].Way, exception);
			}
			else if (Exit is { Way: IlExceptionWay way, Value: { } value })
			{
				Exit = null;
				Enter(way, value, effects.Count, null);
			}
			else
			{
				return;
			}
		}
	}

	private void Throw(Effect effect, int position, IlExceptionWay? way, Term exception)
	{
		Thrown.Add(effect);
		bool isCall = effect.Kind is EffectKind.Call or EffectKind.VirtualCall;
		Enter(way, exception, isCall ? position + 1 : position, isCall ? null : effect);
	}

	/// <summary>
	/// Goes on in a handler.
	/// </summary>
	/// <param name="way">Where the exception goes, or null if it leaves the method.</param>
	/// <param name="exception">The exception.</param>
	/// <param name="count">The number of effects that have happened.</param>
	/// <param name="thrown">The effect that has thrown the exception instead of happening, or null.</param>
	private void Enter(IlExceptionWay? way, Term exception, int count, Effect? thrown)
	{
		if (Thrown.Count > MaximumThrows)
		{
			throw new StubException(StubReason.WorkLimit);
		}
		IReadOnlyList<Effect> effects = Recorder.Effects;
		before.AddRange(effects.Take(count).Skip(repeated));
		if (thrown is not null)
		{
			before.Add(thrown);
		}
		part = createPart(Expansion, exceptions);
		foreach (Effect effect in effects.Take(count))
		{
			Recorder.Way = effect.Way;
			EffectRepetition.Repeat(Recorder, effect, effect.Arguments);
		}
		repeated = Recorder.Effects.Count;
		seen = repeated;
		if (way is null)
		{
			Exit = new IlExit(IlExitKind.Throw, exception, state.Next);
			return;
		}
		Exit = null;
		IlState next = new(state.Method, state.Code, way.Dispatch,
			[.. state.Arguments.Select((a, i) => Create(a, way.Arguments[i]))], [.. state.Locals.Select((l, i) => Create(l, way.Locals[i]))], state.IsInputOfIl2Cpp)
		{
			Incoming = exception,
		};
		next.Handlers.AddRange(way.Handlers);
		state = next;

		static IlSlot Create(IlSlot slot, IlValue? value)
		{
			return slot.Address is { } address ? new IlSlot(slot.Type, address) : new IlSlot(slot.Type, value!);
		}
	}
}
