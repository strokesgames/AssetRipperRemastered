using AssetRipper.ShaderDecompiler.Results;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// The report of one exported shader.
/// </summary>
public sealed class ShaderRecoveryEntry
{
	/// <summary>
	/// Creates an entry.
	/// </summary>
	/// <param name="name">The shader name.</param>
	/// <param name="filePath">The path the shader was exported to.</param>
	public ShaderRecoveryEntry(string name, string filePath)
	{
		Name = name;
		FilePath = filePath;
	}

	/// <summary>
	/// The shader name, such as Universal Render Pipeline/Lit.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The path the shader was exported to.
	/// </summary>
	public string FilePath { get; }

	/// <summary>
	/// The graphics API whose programs were decompiled, or empty when none was selected.
	/// </summary>
	public string Platform { get; set; } = string.Empty;

	/// <summary>
	/// The graphics APIs the shader has programs for.
	/// </summary>
	public List<string> AvailablePlatforms { get; } = [];

	/// <summary>
	/// How completely the shader was decompiled.
	/// </summary>
	public DecompilationStatus Status { get; set; } = DecompilationStatus.Failed;

	/// <summary>
	/// What was written.
	/// </summary>
	public ShaderExportOutput Output { get; set; } = ShaderExportOutput.DummyFallback;

	/// <summary>
	/// Why the shader is partial, failed or was not decompiled.
	/// </summary>
	public List<string> Reasons { get; } = [];

	/// <summary>
	/// The passes, in sub-shader order.
	/// </summary>
	public List<ShaderRecoveryPass> Passes { get; } = [];

	/// <summary>
	/// The time the decompiler took for this shader.
	/// </summary>
	public TimeSpan DecompilationTime { get; set; }

	/// <summary>
	/// The Shader Graph reconstruction result, or null when reconstruction is off or the shader is not a Shader Graph candidate.
	/// </summary>
	public ShaderGraphRecoveryEntry? ShaderGraph { get; set; }

	/// <summary>
	/// The keyword variants found in all passes.
	/// </summary>
	public int VariantsFound => Passes.Sum(p => p.VariantsFound);

	/// <summary>
	/// The keyword variants written in all passes.
	/// </summary>
	public int VariantsEmitted => Passes.Sum(p => p.VariantsEmitted);

	/// <summary>
	/// Copies the platforms, status, reasons and passes of a decompilation result.
	/// </summary>
	public void Fill(ShaderDecompilationResult result)
	{
		Platform = result.Platform.ToString();
		AvailablePlatforms.Clear();
		AvailablePlatforms.AddRange(result.AvailablePlatforms.Select(p => p.ToString()));
		Status = result.Status;
		foreach (string reason in result.Reasons)
		{
			AddReason(reason);
		}
		Passes.Clear();
		foreach (PassReport pass in result.Passes)
		{
			Passes.Add(CreatePass(pass));
		}
	}

	/// <summary>
	/// Adds a shader-level reason unless it is already listed.
	/// </summary>
	public void AddReason(string reason)
	{
		if (!Reasons.Contains(reason, StringComparer.Ordinal))
		{
			Reasons.Add(reason);
		}
	}

	private static ShaderRecoveryPass CreatePass(PassReport pass)
	{
		ReasonCounter reasons = new();
		foreach (string reason in pass.Reasons)
		{
			reasons.Add(reason);
		}
		int partial = 0;
		int failed = 0;
		foreach (VariantReport variant in pass.Variants)
		{
			if (!variant.Emitted)
			{
				continue;
			}
			if (variant.Status == DecompilationStatus.Partial)
			{
				partial++;
			}
			else if (variant.Status == DecompilationStatus.Failed)
			{
				failed++;
			}
			foreach (string reason in variant.Reasons)
			{
				reasons.Add(reason);
			}
			foreach (StageReport stage in variant.Stages)
			{
				foreach (string reason in stage.Reasons)
				{
					reasons.Add($"{stage.Stage}: {reason}");
				}
			}
		}
		return new ShaderRecoveryPass(
			pass.SubShaderIndex,
			pass.PassIndex,
			pass.Kind,
			pass.Name,
			pass.Status,
			pass.VariantsFound,
			pass.VariantsEmitted,
			partial,
			failed,
			pass.UnsupportedStages.ToArray(),
			reasons.ToList());
	}
}
