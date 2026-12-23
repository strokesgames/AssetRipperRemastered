namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What happens when an exception leaves a state of a Windows function.
/// </summary>
/// <param name="Next">The state around it, or -1 if there is none.</param>
/// <param name="Action">The address of the code that runs then, or zero.</param>
internal readonly record struct WindowsUnwind(int Next, ulong Action)
{
	/// <summary>
	/// Whether any code runs.
	/// </summary>
	public bool HasAction => Action != 0;
}
