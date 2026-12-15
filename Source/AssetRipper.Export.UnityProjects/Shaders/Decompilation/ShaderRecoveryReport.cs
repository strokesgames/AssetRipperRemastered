using AssetRipper.Export.Configuration;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Collects what happened to every shader of an export with shader decompilation on.
/// </summary>
public sealed class ShaderRecoveryReport
{
	private readonly Lock gate = new();
	private readonly List<ShaderRecoveryEntry> entries = [];
	private readonly List<ShaderRecoveryEntry> computeShaderEntries = [];

	/// <summary>
	/// Creates an empty report.
	/// </summary>
	/// <param name="unityVersion">The Unity version of the exported project.</param>
	/// <param name="shaderExportMode">The shader export format of the export, <see cref="ShaderExportMode.Decompile"/> when it decompiles.</param>
	/// <param name="shaderGraphReconstruction">Whether Shader Graph reconstruction is on.</param>
	/// <param name="shaderGraphReconstructor">The name of the installed Shader Graph reconstructor, or null.</param>
	public ShaderRecoveryReport(UnityVersion unityVersion, ShaderExportMode shaderExportMode, bool shaderGraphReconstruction, string? shaderGraphReconstructor)
	{
		UnityVersion = unityVersion;
		ShaderExportMode = shaderExportMode;
		ShaderGraphReconstruction = shaderGraphReconstruction;
		ShaderGraphReconstructor = shaderGraphReconstructor;
	}

	/// <summary>
	/// The Unity version of the exported project.
	/// </summary>
	public UnityVersion UnityVersion { get; }

	/// <summary>
	/// The shader export format of the export, <see cref="ShaderExportMode.Decompile"/> when it decompiles.
	/// </summary>
	public ShaderExportMode ShaderExportMode { get; }

	/// <summary>
	/// Whether Shader Graph reconstruction is on.
	/// </summary>
	public bool ShaderGraphReconstruction { get; }

	/// <summary>
	/// The name of the installed Shader Graph reconstructor, or null when none is installed.
	/// </summary>
	public string? ShaderGraphReconstructor { get; }

	/// <summary>
	/// Adds the entry of an exported shader.
	/// </summary>
	public void Add(ShaderRecoveryEntry entry)
	{
		lock (gate)
		{
			entries.Add(entry);
		}
	}

	/// <summary>
	/// Adds the entry of a compute shader.
	/// </summary>
	public void AddComputeShader(ShaderRecoveryEntry entry)
	{
		lock (gate)
		{
			computeShaderEntries.Add(entry);
		}
	}

	/// <summary>
	/// The compute shader entries, ordered by name and path.
	/// </summary>
	public IReadOnlyList<ShaderRecoveryEntry> GetComputeShaderEntries()
	{
		lock (gate)
		{
			return computeShaderEntries
				.OrderBy(e => e.Name, StringComparer.Ordinal)
				.ThenBy(e => e.FilePath, StringComparer.Ordinal)
				.ToArray();
		}
	}

	/// <summary>
	/// The entries, ordered by shader name and path.
	/// </summary>
	public IReadOnlyList<ShaderRecoveryEntry> GetEntries()
	{
		lock (gate)
		{
			return entries
				.OrderBy(e => e.Name, StringComparer.Ordinal)
				.ThenBy(e => e.FilePath, StringComparer.Ordinal)
				.ToArray();
		}
	}
}
