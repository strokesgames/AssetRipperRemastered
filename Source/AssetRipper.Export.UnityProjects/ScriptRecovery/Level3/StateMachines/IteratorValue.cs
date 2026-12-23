namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// What is known about a value on the evaluation stack of <c>MoveNext</c>.
/// </summary>
/// <param name="Kind">What it is.</param>
/// <param name="Number">The number that belongs to it, or the index of the local.</param>
internal readonly record struct IteratorValue(IteratorValueKind Kind, int Number = 0)
{
	/// <summary>
	/// Whether it is any value that the source could have.
	/// </summary>
	public bool IsPlain => Kind is IteratorValueKind.Other or IteratorValueKind.Number;

	/// <summary>
	/// The number if the value is one.
	/// </summary>
	public int? KnownNumber => Kind is IteratorValueKind.Number ? Number : null;
}
