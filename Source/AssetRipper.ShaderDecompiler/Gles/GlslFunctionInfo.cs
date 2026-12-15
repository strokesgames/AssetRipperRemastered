namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A user-defined GLSL function.
/// </summary>
/// <param name="Name">The GLSL name.</param>
/// <param name="HlslName">The HLSL name, which differs when the other stage defines another function with the same name.</param>
/// <param name="ReturnType">The return type.</param>
/// <param name="Parameters">The parameter types.</param>
internal sealed record class GlslFunctionInfo(string Name, string HlslName, GlslType ReturnType, IReadOnlyList<GlslType> Parameters);
