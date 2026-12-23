using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Creates the handler table of an image.
/// </summary>
internal static class HandlerTables
{
	/// <summary>
	/// Creates the table in the form of the image's platform.
	/// </summary>
	/// <param name="image">The image.</param>
	/// <param name="unwindTable">Where the functions of the image start and end.</param>
	public static IHandlerTable Create(INativeImage image, IUnwindTable unwindTable)
	{
		return image.Platform is NativePlatform.Windows ? new WindowsHandlerTable(image, unwindTable) : new ElfHandlerTable(image);
	}
}
