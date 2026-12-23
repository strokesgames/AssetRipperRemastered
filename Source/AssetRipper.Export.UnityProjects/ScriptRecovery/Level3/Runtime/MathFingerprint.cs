namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What identifies a function of the C runtime by its code.
/// </summary>
/// <param name="Start">The first two bytes, which no address is a part of.</param>
/// <param name="Length">The number of bytes.</param>
/// <param name="Hash">The hash of the code, see <see cref="MathLibrary.GetHash"/>.</param>
/// <param name="Function">What the function computes, or null if it only looks at the processor and jumps to one of two others.</param>
internal sealed record MathFingerprint(ushort Start, int Length, string Hash, NativeNumberFunction? Function)
{
	/// <summary>
	/// The number of bytes of a hash.
	/// </summary>
	public const int HashSize = 16;
}
