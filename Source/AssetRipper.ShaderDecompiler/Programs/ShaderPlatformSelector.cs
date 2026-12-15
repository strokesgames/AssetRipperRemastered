using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// Chooses which graphics API blob of a shader to decompile.
/// </summary>
internal static class ShaderPlatformSelector
{
	/// <summary>
	/// The order in which platforms are preferred when none is requested: the best supported code path first.
	/// Metal comes before OpenGL because its clip space, depth range and texture origin are Direct3D's.
	/// </summary>
	public static IReadOnlyList<GPUPlatform> Preference { get; } =
	[
		GPUPlatform.D3D11,
		GPUPlatform.Vulkan,
		GPUPlatform.Metal,
		GPUPlatform.Gles3x,
		GPUPlatform.GlCore,
		GPUPlatform.Gles20,
		GPUPlatform.D3D11_9x,
		GPUPlatform.D3D9,
	];

	/// <summary>
	/// Reads the shader's <c>platforms</c> list. Its order defines the blob index of each platform.
	/// </summary>
	public static IReadOnlyList<GPUPlatform> GetPlatforms(IShader shader)
	{
		if (!shader.Has_Platforms() || shader.Platforms is null)
		{
			return [];
		}
		GPUPlatform[] result = new GPUPlatform[shader.Platforms.Count];
		for (int i = 0; i < result.Length; i++)
		{
			result[i] = unchecked((GPUPlatform)shader.Platforms[i]);
		}
		return result;
	}

	/// <summary>
	/// Selects a platform and its blob index.
	/// </summary>
	/// <param name="platforms">The shader's platform list.</param>
	/// <param name="requested">The platform to use, or null to pick the preferred one.</param>
	/// <param name="platform">The selected platform.</param>
	/// <param name="platformIndex">The index of the selected platform in <paramref name="platforms"/>, which is also its blob index.</param>
	/// <returns>True when a platform was found.</returns>
	public static bool TrySelect(IReadOnlyList<GPUPlatform> platforms, GPUPlatform? requested, out GPUPlatform platform, out int platformIndex)
	{
		if (requested is { } wanted)
		{
			platformIndex = IndexOf(platforms, wanted);
			platform = wanted;
			return platformIndex >= 0;
		}

		foreach (GPUPlatform candidate in Preference)
		{
			platformIndex = IndexOf(platforms, candidate);
			if (platformIndex >= 0)
			{
				platform = candidate;
				return true;
			}
		}

		platform = GPUPlatform.Unknown;
		platformIndex = -1;
		return false;
	}

	private static int IndexOf(IReadOnlyList<GPUPlatform> platforms, GPUPlatform platform)
	{
		for (int i = 0; i < platforms.Count; i++)
		{
			if (platforms[i] == platform)
			{
				return i;
			}
		}
		return -1;
	}
}
