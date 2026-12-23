using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Creates the unwind table of an image.
/// </summary>
internal static class UnwindTables
{
	/// <summary>
	/// Reads the table in the form of the image's platform. An image without a table gives one that is always
	/// <see cref="UnwindLookup.Unreadable"/>.
	/// </summary>
	public static IUnwindTable Create(INativeImage image)
	{
		return image.Platform switch
		{
			NativePlatform.Windows => new PeUnwindTable(image),
			NativePlatform.SystemV or NativePlatform.Arm64 => new ElfUnwindTable(image),
			_ => throw new ArgumentOutOfRangeException(nameof(image), image.Platform, null),
		};
	}
}
