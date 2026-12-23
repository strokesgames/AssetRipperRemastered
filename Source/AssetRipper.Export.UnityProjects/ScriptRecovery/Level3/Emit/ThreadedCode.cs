using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Recognizes methods that work on the same data as other threads.
/// </summary>
/// <remarks>
/// <para>
/// Usually a value that the machine code has read once can be read again in the source as long as the method itself changes nothing in
/// between, and that is how the source mostly was before the compiler joined the reads. But a loop around
/// <c>Interlocked.CompareExchange</c> only works if the old value, the new value and the comparison come from one single read.
/// </para>
/// <para>
/// So such a method reads every location exactly as often as the machine code does. The proof cannot show the difference, because it
/// looks at one thread only.
/// </para>
/// </remarks>
internal static class ThreadedCode
{
	private const string ThreadingNamespace = "System.Threading";

	/// <summary>
	/// Whether a method uses anything that is made for several threads.
	/// </summary>
	public static bool IsIn(LiftedMethod method)
	{
		return method.Blocks.Any(b => b.Effects.Any(e => e.Kind is EffectKind.MemoryBarrier || e.Method is { Owner.Definition.Namespace.Value: ThreadingNamespace }));
	}
}
