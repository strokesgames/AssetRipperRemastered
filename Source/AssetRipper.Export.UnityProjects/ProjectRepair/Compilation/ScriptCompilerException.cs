namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// The compiler of the Unity editor did not do its work: it could not be started, or it ended without saying what is wrong.
/// </summary>
internal sealed class ScriptCompilerException : Exception
{
	public ScriptCompilerException(string message) : base(message)
	{
	}

	public ScriptCompilerException(string message, Exception innerException) : base(message, innerException)
	{
	}
}
