using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A part of a method that is entered only at its start and left only at its end.
/// </summary>
/// <remarks>
/// <para>
/// A block is closed: its terms mention only the arguments of the method, handles, the block's own
/// <see cref="Parameters"/>, and the results and memory of the block itself. Whatever a later block needs is passed along every edge.
/// The checker can then prove one block at a time.
/// </para>
/// <para>
/// Memory starts with a new epoch in each block. Nothing is lost, because every store is an effect that both sides must agree on
/// before the block ends; a value that was read earlier is passed as a parameter.
/// </para>
/// </remarks>
internal sealed class LiftedBlock
{
	/// <summary>
	/// The position of the block in <see cref="LiftedMethod.Blocks"/>.
	/// </summary>
	public int Index { get; }

	/// <summary>
	/// The address of the first instruction. Only for messages.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// The values that differ between the ways into the block. Each is the <see cref="TermKind.Symbol"/> with the number of the block
	/// and its own position. A parameter that can be a reference has a reference type.
	/// </summary>
	public ImmutableArray<Term> Parameters { get; }

	/// <summary>
	/// References that are not null on entry: <c>this</c> of a class, and what every way into the block has checked or compared with
	/// null.
	/// </summary>
	/// <remarks>
	/// The lifter states these facts, and the checker proves them again for each edge before it relies on them. The entry has no edge
	/// and states only what <see cref="EntryFacts"/> allows. The order is that of <see cref="Term.Id"/>.
	/// </remarks>
	public ImmutableArray<Term> KnownNonNull { get; }

	/// <summary>
	/// Classes whose static constructor has run on entry, on every way into the block.
	/// </summary>
	/// <inheritdoc cref="KnownNonNull"/>
	public ImmutableArray<ManagedType> InitializedClasses { get; }

	/// <summary>
	/// Conditions that hold on entry, on every way into the block, because of a branch or because an exception would have been thrown
	/// before. One that does not hold is stated as its <see cref="TermKind.Not"/>.
	/// </summary>
	/// <remarks>
	/// They matter where a compiler has left out a check that IL always makes, for example of an index that was compared with the length
	/// before. The checker proves them like the other facts. The entry has none.
	/// </remarks>
	public ImmutableArray<Term> KnownConditions { get; }

	/// <summary>
	/// What the block does, in order.
	/// </summary>
	public ImmutableArray<Effect> Effects { get; }

	/// <summary>
	/// How the block ends.
	/// </summary>
	public BlockExit Exit { get; }

	public LiftedBlock(int index, ulong address, ImmutableArray<Term> parameters, ImmutableArray<Term> knownNonNull, ImmutableArray<ManagedType> initializedClasses, ImmutableArray<Effect> effects, BlockExit exit, ImmutableArray<Term> knownConditions = default)
	{
		Index = index;
		Address = address;
		Parameters = parameters;
		KnownNonNull = knownNonNull;
		InitializedClasses = initializedClasses;
		KnownConditions = knownConditions.IsDefault ? [] : knownConditions;
		Effects = effects;
		Exit = exit;
	}
}
