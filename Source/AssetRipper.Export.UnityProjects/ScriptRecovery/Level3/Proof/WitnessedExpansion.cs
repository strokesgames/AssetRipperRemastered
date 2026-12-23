using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Evaluates the methods that the witness names in place of their calls.
/// </summary>
/// <remarks>
/// The witness only says where to do that. What the method does comes from the exported body for the accessor of an auto-property, and
/// from the machine code of the method for everything else. A claim about a method of which that is not known changes nothing: the call
/// stays a call, and the machine code of the caller does not have it.
/// </remarks>
internal sealed class WitnessedExpansion : IIlExpansion
{
	private readonly IlContext context;
	private readonly IlPaths paths;
	private readonly ICalleeSummaries summaries;
	private readonly LiftedMethod method;
	private readonly InliningOrder? order;
	private readonly ITypeLayout layout;
	private readonly IReadOnlyDictionary<int, ImmutableArray<CalleeFrame>> calls;
	private readonly IReadOnlySet<ManagedMethod> machineCalls;
	private readonly AccessorExpansion accessors;

	/// <param name="method">The machine code of the method whose body it is.</param>
	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="paths">The path.</param>
	/// <param name="summaries">What methods do.</param>
	/// <param name="order">Which methods may be called, or null if that is known already.</param>
	/// <param name="layout">The parts of structures.</param>
	/// <param name="calls">The indices of the calls to replace, and the frame variables that the code of their callees uses.</param>
	/// <param name="machineCalls">The methods that the machine code calls.</param>
	public WitnessedExpansion(LiftedMethod method, IlContext context, IlPaths paths, ICalleeSummaries summaries, InliningOrder? order, ITypeLayout layout, IReadOnlyDictionary<int, ImmutableArray<CalleeFrame>> calls, IReadOnlySet<ManagedMethod> machineCalls)
	{
		this.layout = layout;
		this.order = order;
		this.method = method;
		this.machineCalls = machineCalls;
		this.context = context;
		this.paths = paths;
		this.summaries = summaries;
		this.calls = calls;
		accessors = new AccessorExpansion(context);
	}

	/// <inheritdoc/>
	public IlExit? Evaluate(IlState caller, int index, ManagedMethod method, ImmutableArray<Term> arguments, Func<IlState, IlExit> evaluate)
	{
		if (!calls.TryGetValue(index, out ImmutableArray<CalleeFrame> frames))
		{
			return null;
		}
		bool isInLocal = method is { HasThis: true, Owner.Kind: ManagedTypeKind.Struct } && FindSlot(caller, arguments[0]) is not null;
		if (!isInLocal && accessors.Evaluate(caller, index, method, arguments, evaluate) is { } exit)
		{
			return exit;
		}
		if (summaries.FindMeaning(method) is not { } meaning)
		{
			return null;
		}
		CheckOrder(meaning);
		Dictionary<IlSlot, StructurePlace> slots = [];
		Dictionary<int, StructurePlace> places = FindPlaces(caller, method, arguments, slots);
		CalleeReplay replay = new(summaries, machineCalls, layout, context.Terms, context.Recorder, paths.Conditions, paths.Decide, new KnownFrames(frames, this.method.Variables));
		// The instruction has initialized the class of the method, unless Unity does that before all other code.
		BlockExitKind ending = replay.Run(meaning, arguments, places, t => t == method.Owner && EmissionRules.GetInitializedClass(caller.Method, method) is null, out Term? value)
			?? throw IlEvaluationException.Unknown($"the code of {method} at this place");
		foreach ((IlSlot slot, StructurePlace place) in slots)
		{
			slot.Value = context.FromLocation(place.Value, slot.Type);
		}
		return new IlExit(ending is BlockExitKind.Throw ? IlExitKind.Throw : IlExitKind.Return, value, index);
	}

	/// <inheritdoc/>
	public Term? Construct(int index, ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		if (!calls.TryGetValue(index, out ImmutableArray<CalleeFrame> frames) || summaries.FindMeaning(constructor) is not { } meaning)
		{
			return null;
		}
		CheckOrder(meaning);
		StructurePlace place = StructurePlace.Create(context.Terms, layout, constructor.Owner, null);
		CalleeReplay replay = new(summaries, machineCalls, layout, context.Terms, context.Recorder, paths.Conditions, paths.Decide, new KnownFrames(frames, this.method.Variables));
		// Creating a structure does not run its static constructor, so nothing has initialized its class here.
		return replay.Run(meaning, arguments.Insert(0, place.Value), new Dictionary<int, StructurePlace> { [0] = place }, t => false, out _) is BlockExitKind.Return
			? place.Value
			: throw IlEvaluationException.Unknown($"the code of {constructor} at this place");
	}

	/// <inheritdoc/>
	public Term? CreateVariable(ManagedType type)
	{
		return accessors.CreateVariable(type);
	}

	/// <summary>
	/// Makes sure that methods with the same code do not become calls of each other.
	/// </summary>
	private void CheckOrder(CalleeMeaning callee)
	{
		if (order?.IsAllowed(method.Method, callee) == false)
		{
			throw IlEvaluationException.Unknown($"{callee.Method.Method} could call the method again");
		}
	}

	/// <summary>
	/// The local or argument in which an address lies, if the machine code has no memory for it, and the address of its start.
	/// </summary>
	private static (IlSlot Slot, Term Root)? FindSlot(IlState caller, Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Arguments: [Term container] })
		{
			address = container;
		}
		if (address.Kind is not TermKind.VariableAddress || address.Value < (UInt128)IlEvaluator.PrivateVariableStart)
		{
			return null;
		}
		int number = (int)address.Value - IlEvaluator.PrivateVariableStart;
		return (number < caller.Locals.Length ? caller.Locals[number] : caller.Arguments[number - caller.Locals.Length], address);
	}

	/// <summary>
	/// The locals and arguments to which managed pointers in the arguments lead, if the machine code has no memory for them.
	/// </summary>
	/// <param name="caller">The state of the caller.</param>
	/// <param name="method">The method that is called.</param>
	/// <param name="arguments">Its arguments.</param>
	/// <param name="slots">Gets the structure in each of the locals and arguments, which the call can change.</param>
	private Dictionary<int, StructurePlace> FindPlaces(IlState caller, ManagedMethod method, ImmutableArray<Term> arguments, Dictionary<IlSlot, StructurePlace> slots)
	{
		Dictionary<int, StructurePlace> places = [];
		for (int i = 0; i < arguments.Length; i++)
		{
			if (method.ArgumentTypes[i].Kind is not ManagedTypeKind.ByReference)
			{
				continue;
			}
			if (FindSlot(caller, arguments[i]) is not var (slot, root))
			{
				continue;
			}
			if (slot.Type.Kind is not ManagedTypeKind.Struct)
			{
				throw IlEvaluationException.Unknown($"a pointer to a {slot.Type} for {method}");
			}
			if (!slots.TryGetValue(slot, out StructurePlace? place))
			{
				place = StructurePlace.Create(context.Terms, layout, slot.Type, context.ToLocation(slot.Value!, slot.Type));
				slots.Add(slot, place);
			}
			places.Add(i, place.TryGetPart(StructurePlace.FindPath(arguments[i], root)!.Value, layout, out StructurePlace? part)
				? part
				: throw IlEvaluationException.Unknown($"the pointer {arguments[i]} for {method}"));
		}
		return places;
	}
}
