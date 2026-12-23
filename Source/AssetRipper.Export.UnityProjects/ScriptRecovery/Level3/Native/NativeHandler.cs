namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code of a method that runs because an exception was thrown.
/// </summary>
/// <remarks>
/// The generated code catches every exception and tests its type itself, so all handlers are the same to this class.
/// </remarks>
/// <param name="Index">The number of the handler in its function.</param>
/// <param name="Address">Where the code starts.</param>
/// <param name="Selector">
/// What the second register holds at the start, which tells the code that it is there for an exception object. Not used if there is a
/// <paramref name="Frame"/>.
/// </param>
/// <param name="Frame">How the code finds the frame of the method if it is a function of its own, otherwise null.</param>
internal sealed record NativeHandler(int Index, ulong Address, uint Selector, SeparateHandler? Frame)
{
	/// <summary>
	/// The <see cref="Selector"/> of code that catches nothing. It cleans up and passes the exception on.
	/// </summary>
	public const uint Cleanup = 0;
}
