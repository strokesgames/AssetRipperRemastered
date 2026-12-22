using Cpp2IL.Core.Analysis;
using Cpp2IL.Core.Model.Contexts;
using System.Collections.Concurrent;
using System.Reflection;

namespace AssetRipper.Import.Structure.Assembly.Managers;

/// <summary>
/// Releases a game from the static caches of Cpp2IL, which would otherwise keep every loaded game in memory.
/// </summary>
/// <remarks>
/// <see cref="WriteBarrierRecovery"/> remembers an address for every game whose native code it analyzed, and has no way to forget one.
/// Its cache is private, so it is found by reflection. The type, the name and the binding flags are constants where they are used,
/// so the trimmer and the NativeAOT compiler keep the field.
/// </remarks>
public static class Cpp2IlStaticCaches
{
	/// <summary>
	/// The cache of <see cref="WriteBarrierRecovery"/>, or null if this version of Cpp2IL has no such field.
	/// </summary>
	public static ConcurrentDictionary<ApplicationAnalysisContext, ulong>? WriteBarrierFlagAddresses { get; } =
		typeof(WriteBarrierRecovery).GetField("FlagAddressCache", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) as ConcurrentDictionary<ApplicationAnalysisContext, ulong>;

	/// <summary>
	/// Removes a game from the caches. Analyzing one of its methods afterwards adds it again.
	/// </summary>
	public static void Forget(ApplicationAnalysisContext context)
	{
		WriteBarrierFlagAddresses?.TryRemove(context, out _);
	}
}
