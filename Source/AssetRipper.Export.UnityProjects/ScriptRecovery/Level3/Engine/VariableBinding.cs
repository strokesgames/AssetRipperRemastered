namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The statement that an IL local is a variable of the native frame whose address is used.
/// </summary>
/// <param name="Local">The number of the IL local. Its address is only taken with <c>ldloca</c>.</param>
/// <param name="Variable">The number of the <see cref="FrameVariable"/>.</param>
internal sealed record VariableBinding(int Local, int Variable);
