namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The result of looking for the unwind information of an address.
/// </summary>
internal enum UnwindLookup
{
	/// <summary>There is information, and it could be read completely.</summary>
	Found,
	/// <summary>
	/// The table was read and has nothing for the address. On Windows that means a function that uses no stack and calls nothing,
	/// which cannot have a handler. For ELF it means nothing.
	/// </summary>
	Missing,
	/// <summary>The information or the table is damaged or has an unknown form.</summary>
	Unreadable,
}
