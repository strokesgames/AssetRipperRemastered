namespace AssetRipper.Export.Configuration;

public enum LightmapTextureExportFormat
{
	/// <summary>
	/// Use <see cref="ImageExportFormat.Exr"/> for lightmaps with HDR colors and <see cref="ExportSettings.ImageExportFormat"/> for the others
	/// </summary>
	Exr,
	/// <summary>
	/// Use <see cref="ExportSettings.ImageExportFormat"/>
	/// </summary>
	Image,
	/// <summary>
	/// The internal Unity format
	/// </summary>
	Yaml,
}
