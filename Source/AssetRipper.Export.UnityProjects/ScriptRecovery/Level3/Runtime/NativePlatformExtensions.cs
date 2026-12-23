namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What follows from a platform.
/// </summary>
internal static class NativePlatformExtensions
{
	/// <summary>
	/// The processor that the code of a platform is for.
	/// </summary>
	public static NativeProcessor GetProcessor(this NativePlatform platform)
	{
		return platform switch
		{
			NativePlatform.Windows or NativePlatform.SystemV => NativeProcessor.X64,
			NativePlatform.Arm64 => NativeProcessor.Arm64,
			_ => throw new ArgumentOutOfRangeException(nameof(platform), platform, null),
		};
	}
}
