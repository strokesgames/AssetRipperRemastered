namespace AssetRipper.Import.Structure.Assembly;

public enum ScriptingBackend
{
	Unknown,

	Mono,
	IL2Cpp,
	/// <summary>
	/// The CoreCLR runtime of Unity 7 players.
	/// </summary>
	/// <remarks>
	/// Like Mono players, CoreCLR players ship the original IL of their assemblies.
	/// Their core library is System.Private.CoreLib; mscorlib and netstandard only forward types to it.
	/// </remarks>
	CoreClr,
}
