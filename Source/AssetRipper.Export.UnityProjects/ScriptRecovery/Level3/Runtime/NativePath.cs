using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// One way through a native function, from its entry to the end or to the point where it can no longer be followed.
/// </summary>
/// <param name="Events">What the function does, in order.</param>
/// <param name="End">How the path ends.</param>
/// <param name="Value">The value in <c>rax</c> if the function returns, otherwise null. It has no meaning for a function without a result.</param>
internal sealed record NativePath(ImmutableArray<NativeEvent> Events, NativePathEnd End, Term? Value)
{
	/// <summary>
	/// The calls on the path.
	/// </summary>
	public IEnumerable<NativeCall> Calls => Events.OfType<NativeCall>();
}
