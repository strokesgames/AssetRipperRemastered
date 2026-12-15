namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// An inline sampler state bound to a sub-program, such as <c>sampler_linear_clamp</c>.
/// </summary>
/// <param name="Sampler">The packed sampler state (filter, wrap mode and comparison flags).</param>
/// <param name="BindPoint">The sampler register (s#).</param>
internal sealed record class SamplerParameter(uint Sampler, int BindPoint);
