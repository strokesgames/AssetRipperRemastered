namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// What a GLSL identifier refers to and how it is written in HLSL.
/// </summary>
/// <param name="Name">The GLSL name.</param>
/// <param name="Type">The GLSL type.</param>
/// <param name="Hlsl">The HLSL expression the identifier becomes, such as <c>i.texcoord</c> or <c>_MainTex_ST</c>.</param>
/// <param name="Precedence">The precedence of <paramref name="Hlsl"/>, see <see cref="HlslPrecedence"/>.</param>
/// <param name="MatrixColumns">Set for an HLSLcc column array that the output declares as a matrix.</param>
/// <param name="TransposeOnRead">
/// Whether the variable is a uniform matrix stored in GLSL's own column-major order, which the output transposes on every read to keep
/// the transposed matrix representation described at <see cref="GlslType"/>.
/// </param>
/// <param name="SamplerName">The sampler state name for sampling, for sampler symbols.</param>
internal sealed record class GlslSymbol(string Name, GlslType Type, string Hlsl, int Precedence, GlslMatrixColumns? MatrixColumns = null, bool TransposeOnRead = false, string? SamplerName = null);
