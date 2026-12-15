namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A shader input or output, built from a signature element.
/// </summary>
/// <param name="Format">The HLSL type, such as float4.</param>
/// <param name="Name">The struct member name.</param>
/// <param name="Type">The semantic, such as TEXCOORD1.</param>
/// <param name="Register">The register the element is packed into.</param>
/// <param name="Mask">The register components the element occupies.</param>
/// <param name="IsOutput">Whether this is an output.</param>
internal sealed record class UsilInputOutput(string Format, string Name, string Type, int Register, int Mask, bool IsOutput);
