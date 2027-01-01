namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The compressed texture formats that the graphics card of the browser can read.
/// </summary>
[Flags]
public enum BlockFormats
{
	None = 0,
	/// <summary>
	/// BC1 and BC3, also called DXT1 and DXT5.
	/// </summary>
	S3tc = 1,
	/// <summary>
	/// BC4 and BC5.
	/// </summary>
	Rgtc = 2,
	/// <summary>
	/// BC6H and BC7.
	/// </summary>
	Bptc = 4,
}
