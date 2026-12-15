using System.Text;

namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// One chunk of a DXBC container.
/// </summary>
/// <param name="FourCC">The chunk identifier as a little-endian integer.</param>
/// <param name="Data">The chunk payload, without the identifier and size.</param>
internal sealed record class DxbcChunk(uint FourCC, byte[] Data)
{
	/// <summary>
	/// The chunk identifier as text, such as "SHEX".
	/// </summary>
	public string Name { get; } = Encoding.ASCII.GetString(BitConverter.GetBytes(FourCC));
}
