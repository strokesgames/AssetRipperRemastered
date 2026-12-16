using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderVariant;

namespace AssetRipper.ShaderDecompiler;

/// <summary>
/// Decompiles the compiled kernels of a Unity compute shader back to a <c>.compute</c> source file.
/// </summary>
/// <remarks>
/// <para>
/// The kernels are decompiled from one renderer, the first in <see cref="ComputeRenderer.Preference"/> that the shader has:
/// Direct3D 11, then Direct3D 12, Vulkan, Metal, OpenGL ES 3 and OpenGL Core. When every kernel of that renderer fails, or
/// some do and another renderer decompiles completely, the next renderer is tried, so a shader is only lost when none of its
/// renderers can be decompiled. The result reuses the shader reports: one <see cref="PassReport"/> per kernel, one
/// <see cref="VariantReport"/> per keyword set and one compute <see cref="StageReport"/> per variant.
/// </para>
/// <para>
/// Failures are contained per program: a program that cannot be converted gets an empty kernel and a failed report, so
/// one bad kernel never loses the others. A shader none of whose kernels could be decompiled is reported as failed, and its
/// text must not be used.
/// </para>
/// </remarks>
public static class ComputeShaderDecompilation
{
	/// <summary>
	/// Decompiles <paramref name="shader"/>.
	/// </summary>
	/// <param name="shader">The compute shader asset.</param>
	/// <param name="options">The options, or null for the defaults. <see cref="ShaderDecompilerOptions.Platform"/>, when set, limits
	/// the renderers to those of that platform.</param>
	public static ShaderDecompilationResult Decompile(IComputeShader shader, ShaderDecompilerOptions? options = null)
	{
		options ??= new ShaderDecompilerOptions();
		string name = shader.Name.String;
		List<int> renderers = ComputeShaderReader.GetRenderers(shader);
		List<int> candidates = ComputeRenderer.Preference
			.Where(r => renderers.Contains(r) && ComputeKernelBackends.Find(r) is not null && (options.Platform is null || ComputeRenderer.ToPlatform(r) == options.Platform))
			.ToList();
		if (candidates.Count == 0)
		{
			ShaderDecompilationResult result = CreateResult(name, renderers);
			result.Status = DecompilationStatus.Failed;
			result.Platform = GPUPlatform.Unknown;
			result.Reasons.Add(renderers.Count == 0
				? "The compute shader has no compiled kernels."
				: options.Platform is { } platform && renderers.Any(r => ComputeKernelBackends.Find(r) is not null)
					? $"The compute shader has no kernels for {ComputeRenderer.GetPlatformName(platform)}."
					: $"No compute kernel backend reads the programs of this shader's graphics APIs: {string.Join(", ", renderers.Select(ComputeRenderer.GetName))}.");
			return result;
		}

		ShaderDecompilationResult? best = null;
		int bestRenderer = -1;
		List<(int Renderer, DecompilationStatus Status)> tried = [];
		foreach (int renderer in candidates)
		{
			ShaderDecompilationResult result = Decompile(shader, name, renderers, renderer, options);
			tried.Add((renderer, result.Status));
			if (best is null || Rank(result.Status) < Rank(best.Status))
			{
				best = result;
				bestRenderer = renderer;
			}
			if (result.Status == DecompilationStatus.Ok)
			{
				break;
			}
		}
		// The report says which other renderers were tried, so it explains why the output comes from a later one or is incomplete.
		foreach ((int renderer, DecompilationStatus status) in tried.Where(t => t.Renderer != bestRenderer))
		{
			best!.Reasons.Add($"The {ComputeRenderer.GetName(renderer)} kernels were {(status == DecompilationStatus.Partial ? "only partly" : "not")} decompiled.");
		}
		return best!;
	}

	/// <summary>
	/// Decompiles the kernels of one renderer.
	/// </summary>
	private static ShaderDecompilationResult Decompile(IComputeShader shader, string name, List<int> renderers, int renderer, ShaderDecompilerOptions options)
	{
		ShaderDecompilationResult result = CreateResult(name, renderers);
		result.Platform = ComputeRenderer.ToPlatform(renderer);
		if (renderer != ComputeRenderer.Direct3D11)
		{
			result.Reasons.Add(renderers.Contains(ComputeRenderer.Direct3D11)
				? $"Decompiled from the {ComputeRenderer.GetName(renderer)} kernels, because the Direct3D 11 kernels could not be decompiled completely."
				: $"Decompiled from the {ComputeRenderer.GetName(renderer)} kernels, because the shader has no Direct3D 11 kernels.");
		}

		try
		{
			IComputeShaderVariant variant = ComputeShaderReader.GetVariant(shader, renderer)!;
			List<ComputeKernelSource> kernels = ComputeShaderReader.ReadKernels(variant);
			if (kernels.Count == 0)
			{
				result.Status = DecompilationStatus.Failed;
				result.Reasons.Add("The compute shader has no kernels.");
				return result;
			}
			ComputeShaderWriter writer = new(kernels, ComputeKernelBackends.Find(renderer)!, options, ComputeRenderer.GetName(renderer));
			result.Text = writer.Write(result);
		}
		catch (Exception ex)
		{
			result.Status = DecompilationStatus.Failed;
			result.Text = string.Empty;
			result.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Error(LogCategory.Export, $"Compute shader '{name}' could not be decompiled from its {ComputeRenderer.GetName(renderer)} kernels: {ex}");
			return result;
		}

		result.Status = DecompilationStatusExtensions.Combine(result.Passes.Select(p => p.Status));
		if (result.Status == DecompilationStatus.Skipped)
		{
			result.Status = DecompilationStatus.Failed;
			result.Reasons.Add("No kernel has a program to decompile.");
		}
		return result;
	}

	private static ShaderDecompilationResult CreateResult(string name, List<int> renderers)
	{
		ShaderDecompilationResult result = new(name);
		result.AvailablePlatforms.AddRange(renderers.Select(ComputeRenderer.ToPlatform).Distinct());
		return result;
	}

	/// <summary>
	/// The order of preference of a status: complete, then partial, then failed.
	/// </summary>
	private static int Rank(DecompilationStatus status)
	{
		return status switch
		{
			DecompilationStatus.Ok => 0,
			DecompilationStatus.Partial => 1,
			_ => 2,
		};
	}
}
