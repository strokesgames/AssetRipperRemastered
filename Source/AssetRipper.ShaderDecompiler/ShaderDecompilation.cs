using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler;

/// <summary>
/// Decompiles the compiled programs of a Unity shader back to ShaderLab with HLSL.
/// </summary>
/// <remarks>
/// Direct3D 11 (DXBC and DXIL), Vulkan, OpenGL ES, OpenGL Core and Metal programs are converted to HLSL; other platforms keep their render state
/// and report why their programs are missing.
/// Failures are contained per stage, per variant and per pass, so one bad program never loses the whole shader.
/// </remarks>
public static class ShaderDecompilation
{
	/// <summary>
	/// Decompiles <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The shader asset. It must have a parsed form (Unity 5.5 and later).</param>
	/// <param name="options">The options, or null for the defaults.</param>
	public static ShaderDecompilationResult Decompile(IShader shader, ShaderDecompilerOptions? options = null)
	{
		options ??= new ShaderDecompilerOptions();
		string name = shader.Has_ParsedForm() ? shader.ParsedForm.Name.String : shader.Name.String;
		ShaderDecompilationResult result = new(name);

		if (!shader.Has_ParsedForm())
		{
			result.Status = DecompilationStatus.Failed;
			result.Reasons.Add("The shader has no parsed form; only Unity 5.5 and later are supported.");
			return result;
		}

		IReadOnlyList<GPUPlatform> platforms = ShaderPlatformSelector.GetPlatforms(shader);
		result.AvailablePlatforms.AddRange(platforms);

		ShaderPlatformBlob? blob = null;
		if (ShaderPlatformSelector.TrySelect(platforms, options.Platform, out GPUPlatform platform, out int platformIndex))
		{
			result.Platform = platform;
			try
			{
				blob = ShaderPlatformBlob.Decompress(shader, platformIndex);
			}
			catch (Exception ex)
			{
				result.Reasons.Add($"Could not read the {platform} blob: {ex.Message}");
				Logger.Warning(LogCategory.Export, $"Shader '{name}': could not read the {platform} blob: {ex.Message}");
			}
		}
		else
		{
			result.Platform = options.Platform ?? GPUPlatform.Unknown;
			result.Reasons.Add(options.Platform is { } requested
				? $"The shader has no {requested} programs."
				: "The shader has no programs for a supported platform.");
		}

		try
		{
			ShaderLabWriter writer = new(shader.ParsedForm, blob, result.Platform, shader.Collection.Version, shader.Collection.Platform, options);
			result.Text = NormalizeLineEndings(writer.Write(result));
		}
		catch (Exception ex)
		{
			result.Status = DecompilationStatus.Failed;
			result.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Error(LogCategory.Export, $"Shader '{name}' could not be decompiled: {ex}");
			return result;
		}

		result.Status = DecompilationStatusExtensions.Combine(result.Passes.Select(p => p.Status));
		if (result.Status == DecompilationStatus.Skipped && result.Passes.Count == 0)
		{
			result.Status = DecompilationStatus.Ok;
		}
		if (blob is null && result.Status is DecompilationStatus.Ok or DecompilationStatus.Skipped && result.Reasons.Count > 0)
		{
			result.Status = DecompilationStatus.Failed;
		}
		return result;
	}

	/// <summary>
	/// Writes every line ending of <paramref name="text"/> as a line feed.
	/// </summary>
	/// <remarks>
	/// The writers end lines with line feeds, but the helper functions they copy in are raw string literals, which take the
	/// line endings of the source file. A build from a checkout with CRLF line endings would otherwise write those lines with
	/// CRLF, so the output would depend on how the build machine checked out the source.
	/// </remarks>
	internal static string NormalizeLineEndings(string text)
	{
		return text.Replace("\r\n", "\n", StringComparison.Ordinal);
	}
}
