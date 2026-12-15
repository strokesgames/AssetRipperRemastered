namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A shader input or output, built from a signature element.
/// </summary>
/// <param name="Format">The HLSL type, such as float4.</param>
/// <param name="Name">The struct member name.</param>
/// <param name="Type">The semantic, such as TEXCOORD1.</param>
/// <param name="Register">The register the element is packed into, or -1 for outputs without a register such as SV_Depth.</param>
/// <param name="Mask">The register components the element occupies.</param>
/// <param name="IsOutput">Whether this is an output.</param>
/// <param name="Kind">The component type.</param>
/// <param name="SemanticName">The semantic name without its index, such as TEXCOORD.</param>
/// <param name="SemanticIndex">The semantic index.</param>
/// <param name="SystemValue">The system value type of the signature element, 0 for ordinary values.</param>
internal sealed record class UsilInputOutput(
	string Format,
	string Name,
	string Type,
	int Register,
	int Mask,
	bool IsOutput,
	UsilValueKind Kind,
	string SemanticName,
	int SemanticIndex,
	int SystemValue)
{
	/// <summary>
	/// The number of components.
	/// </summary>
	public int ComponentCount => System.Numerics.BitOperations.PopCount((uint)Mask);

	/// <summary>
	/// The first register component.
	/// </summary>
	public int FirstComponent => Mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(Mask);

	/// <summary>
	/// Whether the semantic is a system value (it starts with SV_).
	/// </summary>
	public bool IsSystemValue => SemanticName.StartsWith("SV_", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Whether this input has the same semantic as <paramref name="other"/>.
	/// </summary>
	public bool HasSameSemantic(UsilInputOutput other)
	{
		return string.Equals(SemanticName, other.SemanticName, StringComparison.OrdinalIgnoreCase) && SemanticIndex == other.SemanticIndex;
	}
}
