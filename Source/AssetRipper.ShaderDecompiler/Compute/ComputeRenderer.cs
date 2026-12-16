using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// The graphics renderers that compute shader variants are compiled for (Unity's <c>GfxDeviceRenderer</c>, stored as the
/// variant's target renderer).
/// </summary>
/// <remarks>
/// Compute shaders store one variant per renderer, unlike shaders, which store one blob per <see cref="GPUPlatform"/>.
/// Direct3D 11 and Direct3D 12 variants both hold DXBC (or DXIL with DXC) programs.
/// </remarks>
internal static class ComputeRenderer
{
	/// <summary>Direct3D 11.</summary>
	public const int Direct3D11 = 2;

	/// <summary>The null renderer, which has no graphics API; Unity stores kernels for it without code it can run.</summary>
	public const int Null = 4;

	/// <summary>OpenGL ES 2.0.</summary>
	public const int OpenGLES20 = 8;

	/// <summary>OpenGL ES 3.x.</summary>
	public const int OpenGLES3 = 11;

	/// <summary>Metal.</summary>
	public const int Metal = 16;

	/// <summary>OpenGL Core.</summary>
	public const int OpenGLCore = 17;

	/// <summary>Direct3D 12.</summary>
	public const int Direct3D12 = 18;

	/// <summary>Vulkan.</summary>
	public const int Vulkan = 21;

	/// <summary>
	/// The renderers kernels are decompiled from, best first. The others are reported as not decompiled.
	/// </summary>
	/// <remarks>
	/// Direct3D comes first, because its programs are what the output is compiled to again. Vulkan programs are converted to
	/// the same intermediate form as Direct3D ones and recompile closest to the Direct3D originals; Metal and OpenGL programs
	/// are translated from source text, and OpenGL keeps more of its own conventions. OpenGL ES 2 has no compute shaders.
	/// </remarks>
	public static IReadOnlyList<int> Preference { get; } = [Direct3D11, Direct3D12, Vulkan, Metal, OpenGLES3, OpenGLCore];

	/// <summary>
	/// The shader platform whose programs a renderer runs, for the report.
	/// </summary>
	public static GPUPlatform ToPlatform(int renderer)
	{
		return renderer switch
		{
			Direct3D11 or Direct3D12 => GPUPlatform.D3D11,
			OpenGLES20 => GPUPlatform.Gles20,
			OpenGLES3 => GPUPlatform.Gles3x,
			Metal => GPUPlatform.Metal,
			OpenGLCore => GPUPlatform.GlCore,
			Vulkan => GPUPlatform.Vulkan,
			_ => GPUPlatform.Unknown,
		};
	}

	/// <summary>
	/// The name of the graphics APIs whose renderers run the programs of <paramref name="platform"/>.
	/// </summary>
	public static string GetPlatformName(GPUPlatform platform)
	{
		List<string> names = [.. Preference.Where(r => ToPlatform(r) == platform).Select(GetName)];
		return names.Count == 0 ? platform.ToString() : string.Join(" or ", names);
	}

	/// <summary>
	/// The name of a renderer.
	/// </summary>
	public static string GetName(int renderer)
	{
		return renderer switch
		{
			Direct3D11 => "Direct3D 11",
			Null => "null renderer",
			OpenGLES20 => "OpenGL ES 2",
			OpenGLES3 => "OpenGL ES 3",
			Metal => "Metal",
			OpenGLCore => "OpenGL Core",
			Direct3D12 => "Direct3D 12",
			Vulkan => "Vulkan",
			_ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"renderer {renderer}"),
		};
	}
}
