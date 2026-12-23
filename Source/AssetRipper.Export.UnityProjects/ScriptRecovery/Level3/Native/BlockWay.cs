using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What one way into a block brings along.
/// </summary>
/// <remarks>
/// What was known about the block before counts as a way too. Then the knowledge about a block can only get less from one pass over
/// the method to the next, and the passes come to an end.
/// </remarks>
internal sealed class BlockWay
{
	private readonly LiftingContext context;
	private readonly NativeState? state;
	private readonly Dictionary<StateLocation, KnownPart> parts = [];
	private readonly IReadOnlySet<Term> nonNull;

	/// <summary>
	/// The bytes on the stack that belong to the same value, from the lower end of the stack.
	/// </summary>
	public IReadOnlyList<(int Start, int End)> StackRuns { get; }

	/// <summary>
	/// What the status flags say.
	/// </summary>
	public ComparisonFlags Flags { get; }

	/// <summary>
	/// The number of bits of the numbers that the flags compare, or 0.
	/// </summary>
	public int FlagWidth { get; }

	/// <summary>
	/// The memory at the end of the way, or null for what was known before, which already is about the memory of the block.
	/// </summary>
	public Term? Memory { get; }

	/// <summary>
	/// The references that are not null.
	/// </summary>
	public IEnumerable<Term> NonNull => nonNull;

	/// <inheritdoc cref="FlowEdge.Conditions"/>
	public HashSet<Term> Conditions { get; }

	/// <inheritdoc cref="FlowEdge.Zeros"/>
	public IReadOnlySet<Term> Zeros { get; }

	/// <inheritdoc cref="FlowEdge.InitializedClasses"/>
	public IReadOnlySet<ManagedType> InitializedClasses { get; }

	/// <inheritdoc cref="FlowEdge.LoadedSlots"/>
	public IReadOnlySet<ulong> LoadedSlots { get; }

	/// <inheritdoc cref="FlowEdge.Variables"/>
	public ImmutableArray<StackVariable> Variables { get; }

	/// <inheritdoc cref="StackFrame.AreVariablesExposed"/>
	public bool AreVariablesExposed { get; }

	/// <summary>
	/// A way through the method.
	/// </summary>
	public BlockWay(LiftingContext context, FlowEdge edge)
	{
		this.context = context;
		state = edge.State;
		Memory = edge.Memory;
		nonNull = edge.NonNull;
		Conditions = [.. edge.Conditions];
		Zeros = edge.Zeros;
		InitializedClasses = edge.InitializedClasses;
		LoadedSlots = edge.LoadedSlots;
		Variables = edge.Variables;
		AreVariablesExposed = state.Frame.AreVariablesExposed;
		// What is below the stack pointer is lost.
		int lowest = NativeState.GetStackOffset(state.Read(state.Registers.StackPointer)) is { } stackPointer ? stackPointer - context.RedZone : int.MaxValue;
		StackRuns = [.. state.Frame.GetRuns(context.Graph.Handlers is not null).Where(r => r.Start >= lowest)];
		(Flags, FlagWidth) = state.Flags switch
		{
			{ Comparison: { } integers, IsCarryCompared: true } => (ComparisonFlags.Integers, integers.Left.Width),
			{ Comparison: { } integers } => (ComparisonFlags.IntegersWithoutCarry, integers.Left.Width),
			{ FloatComparison: { } floats } => (ComparisonFlags.Floats, floats.Left.Width),
			_ => (ComparisonFlags.None, 0),
		};
	}

	/// <summary>
	/// What was known about the block before.
	/// </summary>
	public BlockWay(LiftingContext context, BlockEntry previous)
	{
		this.context = context;
		parts = previous.Parts.ToDictionary(p => p.Location);
		nonNull = previous.NonNull.ToHashSet();
		Conditions = previous.Conditions.ToHashSet();
		Zeros = previous.Zeros.ToHashSet();
		InitializedClasses = previous.InitializedClasses.ToHashSet();
		LoadedSlots = previous.LoadedSlots.ToHashSet();
		Variables = previous.Variables;
		AreVariablesExposed = previous.AreVariablesExposed;
		StackRuns = [.. previous.Parts.Where(p => p.Location.Kind is StateLocationKind.Stack).Select(p => (p.Location.Position, p.Location.Position + p.Value.Width / 8))];
		Flags = previous.Flags;
		FlagWidth = previous.Parts.FirstOrDefault(p => p.Location.Kind is StateLocationKind.Flag).Location.Width;
	}

	/// <summary>
	/// The lower bits of a place, as far as they are defined and can be used in the block, or null.
	/// </summary>
	public Term? GetKnown(StateLocation location)
	{
		if (state is null)
		{
			return FindPart(location) ?? (location == StateLocation.ZeroFlag ? FindZeroFlag() : null);
		}
		if (location.Kind is StateLocationKind.General && state.IsUnread(NativeRegister.General(location.Position))
			|| location.Kind is StateLocationKind.Vector && state.IsUnread(NativeRegister.Vector(location.Position)))
		{
			return null;
		}
		Term value = location.Read(context.Terms, state);
		if (context.IsPortable(value) || BlockParameter.IsFieldAddress(value))
		{
			return value;
		}
		if (value.Kind is TermKind.Undefined)
		{
			// All parts of it are undefined, too.
			return null;
		}
		for (int width = location.Width; width >= 8; width /= 2)
		{
			Term low = context.Terms.Truncate(value, width);
			// The caller's value of a vector register is only complete in the lower half after a call on ARM64.
			if (!low.Contains(TermContents.Inexpressible) || context.IsPortable(low))
			{
				return low;
			}
		}
		return null;
	}

	/// <summary>
	/// The address in a place that is made from a reference and numbers, or null. It has no type, so it cannot be a parameter.
	/// </summary>
	public Term? GetAddress(StateLocation location)
	{
		Term? value = state is null ? FindPart(location)
			: location.Kind is StateLocationKind.General && state.IsUnread(NativeRegister.General(location.Position)) ? null
			: location.Read(context.Terms, state);
		return value is { Width: 64 } && value.Contains(TermContents.ReferenceArithmetic) && !value.Contains(TermContents.Undefined | TermContents.StackAddress | TermContents.RuntimeValue) ? value : null;
	}

	/// <summary>
	/// Whether a value is certainly not null.
	/// </summary>
	public bool IsNonNull(Term reference)
	{
		return nonNull.Contains(reference) || context.Terms.IsZero(reference).IsZero;
	}

	/// <summary>
	/// The type to which the method has cast an object, or null if it has not.
	/// </summary>
	public ManagedType? FindCast(Term reference)
	{
		return Conditions.Select(c => ConditionFacts.FindCast(context.Terms.Not(c), reference)).FirstOrDefault(t => t is { Kind: ManagedTypeKind.Reference });
	}

	/// <inheritdoc cref="WideNumbers.Expand"/>
	public Term Expand(Term value)
	{
		return WideNumbers.Expand(context.Terms, Conditions, value);
	}

	/// <summary>
	/// Whether two values are certainly the same at the end of the way.
	/// </summary>
	public bool AreSame(Term a, Term b)
	{
		return WideNumbers.AreSame(context.Terms, Conditions, a, b);
	}

	/// <summary>
	/// Whether a condition certainly holds.
	/// </summary>
	/// <remarks>
	/// What was known before has to contain the condition itself, so that the knowledge cannot change without getting less.
	/// </remarks>
	public bool Holds(Term condition)
	{
		return Conditions.Contains(condition) || state is not null && ConditionFacts.IsRefuted(Conditions.Select(context.Terms.Not), IsNonNull, context.Terms.Not(condition));
	}

	private Term? FindZeroFlag()
	{
		if (FindPart(new StateLocation(StateLocationKind.Flag, 0, FlagWidth)) is not { } left || FindPart(new StateLocation(StateLocationKind.Flag, 1, FlagWidth)) is not { } right)
		{
			return null;
		}
		NativeFlags flags = Flags is ComparisonFlags.Floats ? NativeFlags.CompareFloats(context.Terms, left, right) : NativeFlags.Compare(context.Terms, left, right);
		return context.Terms.ZeroExtend(flags.Zero, StateLocation.ZeroFlag.Width);
	}

	private Term? FindPart(StateLocation location)
	{
		if (parts.TryGetValue(location, out KnownPart part))
		{
			return part.Value;
		}
		if (location.Kind is not StateLocationKind.Stack)
		{
			return null;
		}
		// The place may have been a part of a larger one before.
		foreach (KnownPart other in parts.Values)
		{
			// The memory that the caller lends to the method is very far away, so the distance in bits may need more than 32 bits.
			long low = 8L * (location.Position - other.Location.Position);
			if (other.Location.Kind is StateLocationKind.Stack && low >= 0 && low + location.Width <= other.Value.Width)
			{
				return context.Terms.Extract(other.Value, (int)low, location.Width);
			}
		}
		return null;
	}
}
