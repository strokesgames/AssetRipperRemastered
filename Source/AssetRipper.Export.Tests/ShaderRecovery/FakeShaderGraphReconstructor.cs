using AssetRipper.ShaderDecompiler.Reconstruction;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Classes.ClassID_48;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// A Shader Graph reconstructor that returns a fixed result, or throws, and records what it was given.
/// </summary>
internal sealed class FakeShaderGraphReconstructor : IShaderGraphReconstructor
{
	private readonly Func<ShaderGraphReconstructionResult> reconstruct;

	public FakeShaderGraphReconstructor(Func<ShaderGraphReconstructionResult> reconstruct)
	{
		this.reconstruct = reconstruct;
	}

	public string Name => "Fake reconstructor";

	public List<ShaderGraphOrigin?> Origins { get; } = [];

	public List<ShaderDecompilationResult> Decompilations { get; } = [];

	public ShaderGraphReconstructionResult Reconstruct(IShader shader, ShaderDecompilationResult decompilation, ShaderGraphOrigin? origin)
	{
		Origins.Add(origin);
		Decompilations.Add(decompilation);
		return reconstruct();
	}

	public static ShaderGraphReconstructionResult Graph(DecompilationStatus status, string text)
	{
		ShaderGraphReconstructionResult result = new();
		result.Status = status;
		result.GraphText = text;
		return result;
	}
}
