namespace AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

/// <summary>
/// Whether the repair may change a script file.
/// </summary>
internal enum ScriptFileState
{
	/// <summary>
	/// The file is exactly what the export writes, so the syntax tree of the decompiler belongs to it.
	/// </summary>
	Exported,
	/// <summary>
	/// The file has the attributes of the assembly and no types. Only whole lines of it can be changed.
	/// </summary>
	AssemblyAttributes,
	/// <summary>
	/// The file has another text than the export writes. Somebody changed it, or it comes from other settings.
	/// </summary>
	Changed,
	/// <summary>
	/// No type of the game belongs to the file, or its types cannot be decompiled again.
	/// </summary>
	Unknown,
}
