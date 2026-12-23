namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// What an iterator is doing at an instruction of its <c>MoveNext</c>.
/// </summary>
internal enum IteratorMode
{
	/// <summary>
	/// It looks for the case of its state. If there is none, it does nothing.
	/// </summary>
	Entry,
	/// <summary>
	/// It goes on after the last <c>yield return</c>, but the state still says so. An exception would make it go on there again.
	/// </summary>
	Resumed,
	/// <summary>
	/// It runs, and the state says that.
	/// </summary>
	Running,
	/// <summary>
	/// It has a value for its caller and not the next state yet.
	/// </summary>
	Yielding,
	/// <summary>
	/// It has a value and the next state.
	/// </summary>
	Yielded,
}
