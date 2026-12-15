namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A stage input or output declared in GLSL.
/// </summary>
/// <param name="Name">The GLSL name.</param>
/// <param name="Type">The GLSL type.</param>
/// <param name="Qualifiers">The declaration qualifiers, for interpolation and the output location.</param>
internal sealed record class GlesInterfaceVariable(string Name, GlslType Type, GlslQualifiers Qualifiers);
