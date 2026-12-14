namespace AssetRipper.Import.Structure.Assembly;

/// <summary>
/// Questions about a <see cref="ScriptingBackend"/> that more than one backend answers the same way.
/// </summary>
public static class ScriptingBackendExtensions
{
	/// <summary>
	/// Whether the game ships its managed assemblies with their original IL, which is true for Mono and CoreCLR players.
	/// </summary>
	/// <remarks>
	/// IL2CPP games only have metadata and native code, so their assemblies are rebuilt and their method bodies are recovered.
	/// </remarks>
	public static bool HasOriginalIL(this ScriptingBackend backend)
	{
		return backend is ScriptingBackend.Mono or ScriptingBackend.CoreClr;
	}
}
