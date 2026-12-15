namespace AssetRipper.ShaderDecompiler.DirectX;

/// <summary>
/// One element of an input, output or patch constant signature.
/// </summary>
/// <param name="SemanticName">The semantic name, such as TEXCOORD or SV_Position.</param>
/// <param name="SemanticIndex">The semantic index.</param>
/// <param name="SystemValue">The system value type.</param>
/// <param name="ComponentType">The component type (1 = uint, 2 = int, 3 = float).</param>
/// <param name="Register">The register the element is packed into.</param>
/// <param name="Mask">The components of the register the element occupies.</param>
/// <param name="ReadWriteMask">For inputs the components that are read; for outputs the components that are never written.</param>
/// <param name="Stream">The geometry shader stream, 0 elsewhere.</param>
/// <param name="MinPrecision">The minimum precision (0 = default, 1 = float16, 2 = float2_8, 4 = sint16, 5 = uint16).</param>
internal sealed record class DxbcSignatureElement(
	string SemanticName,
	int SemanticIndex,
	int SystemValue,
	int ComponentType,
	int Register,
	byte Mask,
	byte ReadWriteMask,
	int Stream,
	int MinPrecision)
{
	/// <summary>
	/// The number of components in <see cref="Mask"/>.
	/// </summary>
	public int ComponentCount => System.Numerics.BitOperations.PopCount(Mask);

	/// <summary>
	/// The index of the first component in <see cref="Mask"/>.
	/// </summary>
	public int FirstComponent => Mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(Mask);
}
