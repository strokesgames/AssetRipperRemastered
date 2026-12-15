using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A vertex channel binding of a sub-program (SerializedBindChannel).
/// </summary>
/// <param name="Source">The ShaderChannel the data comes from.</param>
/// <param name="Target">The vertex component it binds to.</param>
internal readonly record struct ShaderBindChannel(uint Source, VertexComponent Target);
