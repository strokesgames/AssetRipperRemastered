using AssetRipper.ShaderDecompiler.Blobs;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Names the resource, sampler and unordered access view registers of a program from Unity's parameter metadata.
/// </summary>
/// <remarks>
/// Unity binds resources by name, so the names must be the original ones: textures and buffers by their parameter name,
/// samplers as <c>sampler</c> followed by the name of the texture that owns them, or by their inline sampler state.
/// A register Unity has no name for gets a placeholder name so that the output still compiles.
/// </remarks>
internal static class ShaderResourceNames
{
	/// <summary>
	/// The name of the texture or buffer bound to t<paramref name="register"/>.
	/// </summary>
	public static string GetResourceName(ShaderParameters parameters, int register)
	{
		foreach (TextureParameter texture in parameters.Textures)
		{
			if (texture.Index == register)
			{
				return texture.Name;
			}
		}
		foreach (BufferBinding buffer in parameters.Buffers)
		{
			if (buffer.Index == register)
			{
				return buffer.Name;
			}
		}
		return string.Create(CultureInfo.InvariantCulture, $"_Resource{register}");
	}

	/// <summary>
	/// The name of the sampler bound to s<paramref name="register"/>.
	/// </summary>
	public static string GetSamplerName(ShaderParameters parameters, int register)
	{
		foreach (TextureParameter texture in parameters.Textures)
		{
			if (texture.SamplerIndex == register)
			{
				return $"sampler{texture.Name}";
			}
		}
		foreach (SamplerParameter sampler in parameters.Samplers)
		{
			if (sampler.BindPoint == register)
			{
				return InlineSamplerNames.GetName(sampler.Sampler);
			}
		}
		return string.Create(CultureInfo.InvariantCulture, $"sampler_Register{register}");
	}

	/// <summary>
	/// The name of the unordered access view bound to u<paramref name="register"/>.
	/// </summary>
	public static string GetUavName(ShaderParameters parameters, int register)
	{
		foreach (UavParameter uav in parameters.Uavs)
		{
			if (uav.Index == register)
			{
				return uav.Name;
			}
		}
		return string.Create(CultureInfo.InvariantCulture, $"_Uav{register}");
	}
}
