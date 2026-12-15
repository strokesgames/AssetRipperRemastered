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
/// The kernels are decompiled from one renderer: Direct3D 11 when the shader has it, otherwise Direct3D 12 (see
/// <see cref="ComputeRenderer.Preference"/>). The result reuses the shader reports: one <see cref="PassReport"/> per kernel,
/// one <see cref="VariantReport"/> per keyword set and one compute <see cref="StageReport"/> per variant.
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
	/// <param name="options">The options, or null for the defaults. <see cref="ShaderDecompilerOptions.Platform"/> is ignored.</param>
	public static ShaderDecompilationResult Decompile(IComputeShader shader, ShaderDecompilerOptions? options = null)
	{
		options ??= new ShaderDecompilerOptions();
		string name = shader.Name.String;
		ShaderDecompilationResult result = new(name);
		List<int> renderers = ComputeShaderReader.GetRenderers(shader);
		result.AvailablePlatforms.AddRange(renderers.Select(ComputeRenderer.ToPlatform).Distinct());

		int renderer = ComputeRenderer.Preference.FirstOrDefault(r => renderers.Contains(r) && ComputeKernelBackends.Find(r) is not null, -1);
		if (renderer < 0)
		{
			result.Status = DecompilationStatus.Failed;
			result.Platform = GPUPlatform.Unknown;
			result.Reasons.Add(renderers.Count == 0
				? "The compute shader has no compiled kernels."
				: $"Compute kernels are decompiled from Direct3D programs only; this shader has {string.Join(", ", renderers.Select(ComputeRenderer.GetName))} programs.");
			return result;
		}
		result.Platform = ComputeRenderer.ToPlatform(renderer);
		if (renderer != ComputeRenderer.Direct3D11)
		{
			result.Reasons.Add($"Decompiled from the {ComputeRenderer.GetName(renderer)} kernels, because the shader has no Direct3D 11 kernels.");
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
			result.Reasons.Add($"{ex.GetType().Name}: {ex.Message}");
			Logger.Error(LogCategory.Export, $"Compute shader '{name}' could not be decompiled: {ex}");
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
}
