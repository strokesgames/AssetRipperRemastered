namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The addresses to which the code of separate handlers is moved.
/// </summary>
internal static class HandlerDistances
{
	/// <summary>
	/// The number of handlers for which there is room. Methods with more are very rare.
	/// </summary>
	public const int MaximumCount = 60;

	/// <summary>
	/// No program on x86-64 or ARM64 has code this far up. The copies of functions that take the place of calls come behind all handlers.
	/// </summary>
	private const ulong First = 1UL << 56;

	/// <summary>
	/// What is added to the addresses of the code of a handler.
	/// </summary>
	/// <param name="handler">The number of the handler.</param>
	public static ulong Get(int handler)
	{
		return First * (ulong)(handler + 1);
	}
}
