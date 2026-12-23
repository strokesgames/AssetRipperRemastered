namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// How the source of an iterator looks.
/// </summary>
internal enum IteratorOutcome
{
	/// <summary>
	/// It has <c>yield return</c>, or <c>yield break</c> if it never returns a value.
	/// </summary>
	Source,
	/// <summary>
	/// It creates an object of the class that the compiler has made, and the source has that class.
	/// </summary>
	Class,
	/// <summary>
	/// It is an iterator without code, because the code could not be recovered.
	/// </summary>
	Stub,
}
