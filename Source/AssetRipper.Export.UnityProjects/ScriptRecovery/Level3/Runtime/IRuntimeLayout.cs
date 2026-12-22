using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Where the fields of the IL2CPP runtime's structures are in this binary.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the runtime part, which starts from the expected offsets of the Unity version and probes each one on its own, because
/// versions have moved single fields while their neighbors stayed. Consumed by the lifter.
/// </para>
/// <para>
/// An offset that is not <see cref="RuntimeOffsetStatus.Proven"/> is not available. The lifter then throws a
/// <see cref="StubException"/> with <see cref="StubReason.RuntimeLayout"/> for a method that needs it; others are not affected.
/// </para>
/// </remarks>
internal interface IRuntimeLayout
{
	/// <summary>
	/// What is known about an offset.
	/// </summary>
	RuntimeOffsetStatus GetStatus(RuntimeOffset offset);

	/// <summary>
	/// The offset in bytes, or false if it is not proven.
	/// </summary>
	bool TryGet(RuntimeOffset offset, out int value);
}
