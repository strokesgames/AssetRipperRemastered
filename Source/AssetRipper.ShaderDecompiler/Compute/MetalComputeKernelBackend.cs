using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Converts Metal kernels: the MSL source of each kernel is translated by <see cref="MslStageTranslator.TranslateKernel"/> and
/// written by <see cref="MetalKernelWriter"/>.
/// </summary>
/// <remarks>
/// <para>
/// Metal sets the threadgroup size when it dispatches, so the size comes from the header Unity writes before the source, or
/// from the size Unity records for the kernel. A kernel compiled to a Metal library has no source and fails with the reason.
/// </para>
/// <para>
/// Views keep the u# register of their Metal binding index, which is the register Unity's Metal compiler numbered them by, and
/// textures and buffers get their t# registers from the order of their binding indices (see <see cref="ComputeTextRegisters"/>).
/// The declarations are handed to the compute shader writer, which writes the ones every kernel declares the same way once.
/// Loose uniforms become <c>$Globals</c> members: Unity's Metal compiler keeps only the uniforms a kernel reads, at offsets of
/// its own, but the shared declarations give every kernel the layout of one source file.
/// </para>
/// </remarks>
internal sealed class MetalComputeKernelBackend : IComputeKernelBackend
{
	/// <summary>
	/// The <c>#pragma require</c> features of the wave and quad intrinsics that SIMD-group and quad-group functions become.
	/// </summary>
	private static readonly string[] WaveFeatures = ["WaveBasic", "WaveVote", "WaveBallot", "WaveMath", "QuadShuffle"];

	/// <inheritdoc/>
	public bool Supports(int renderer)
	{
		return renderer == ComputeRenderer.Metal;
	}

	/// <inheritdoc/>
	public ComputeConvertedKernel Convert(ComputeKernelSource kernel, ComputeKernelProgram program)
	{
		UnityMetalKernel source = UnityMetalKernel.Read(program.Code, program.ThreadGroupSize.Count == 3 ? program.ThreadGroupSize : null);
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(source.Source), UnityMetalKernel.EntryPoint, program.Parameters);
		List<string> lines = ComputeTextJumps.Flatten(MetalKernelWriter.WriteFunction(translation, kernel.Name, source.ThreadGroupSize));
		Dictionary<string, int> shaderResources = ComputeTextRegisters.RankShaderResources(
			program.Parameters.Textures.Select(t => (t.Name, t.Index)), program.Parameters.Buffers.Select(b => (b.Name, b.Index)));
		List<ComputeTextDeclaration> declarations = ComputeTextRegisters.Apply(translation.Declarations.OrderBy(d => (int)d.Kind).Select(ToTextDeclaration), shaderResources);
		IReadOnlyCollection<string> features = translation.RequiresWaveOperations ? WaveFeatures : [];
		string profile = translation.RequiresWaveOperations ? "cs_6_0" : "cs_5_0";
		return new TextComputeKernel(declarations, lines, [.. translation.Unsupported], [.. translation.Assumptions], features, profile);
	}

	/// <summary>
	/// The compute shader form of a Metal declaration.
	/// </summary>
	public static ComputeTextDeclaration ToTextDeclaration(MetalDeclaration declaration)
	{
		ComputeTextDeclarationKind kind = declaration.Kind switch
		{
			MetalDeclarationKind.Struct => ComputeTextDeclarationKind.StructType,
			MetalDeclarationKind.ConstantBuffer => ComputeTextDeclarationKind.ConstantBuffer,
			MetalDeclarationKind.Global => ComputeTextDeclarationKind.Global,
			MetalDeclarationKind.Texture or MetalDeclarationKind.Buffer => ComputeTextDeclarationKind.Resource,
			MetalDeclarationKind.Sampler => ComputeTextDeclarationKind.Sampler,
			MetalDeclarationKind.Constant => ComputeTextDeclarationKind.Constant,
			MetalDeclarationKind.GroupShared => ComputeTextDeclarationKind.GroupShared,
			_ => ComputeTextDeclarationKind.Function,
		};
		List<string> identifiers = [declaration.Name];
		if (declaration.Kind == MetalDeclarationKind.ConstantBuffer)
		{
			// Members of a cbuffer are global names in HLSL.
			identifiers.AddRange(MetalVariantWriter.GetMemberNames(declaration));
		}
		return new ComputeTextDeclaration(kind, declaration.Name, declaration.Text, identifiers);
	}
}
