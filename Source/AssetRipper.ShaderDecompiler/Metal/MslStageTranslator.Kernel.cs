using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Metal;

internal static partial class MslStageTranslator
{
	/// <summary>
	/// Translates the compute kernel <paramref name="entryPoint"/> of <paramref name="program"/>, as Unity's compilers write the
	/// kernels of compute shaders for Metal.
	/// </summary>
	/// <remarks>
	/// The kernel's thread position attributes become the compute system values (<c>SV_DispatchThreadID</c>, <c>SV_GroupID</c>,
	/// <c>SV_GroupThreadID</c>, <c>SV_GroupIndex</c>), its <c>threadgroup</c> arrays <c>groupshared</c> variables and its barriers
	/// the <c>*WithGroupSync</c> intrinsics. Metal sets the threadgroup size when it dispatches, so the size Unity records
	/// for the kernel is written by <see cref="MetalKernelWriter"/>.
	/// </remarks>
	/// <param name="program">The parsed program.</param>
	/// <param name="entryPoint">The kernel function name, normally <c>computeMain</c>.</param>
	/// <param name="parameters">Unity's parameters of the kernel, used for the length of struct arrays, or null.</param>
	/// <exception cref="MetalProgramException">The program has no kernel function.</exception>
	public static MetalStageTranslation TranslateKernel(MslProgram program, string entryPoint, ShaderParameters? parameters)
	{
		MslFunctionDeclaration entry = program.EntryPoints.FirstOrDefault(f => string.Equals(f.Name, entryPoint, StringComparison.Ordinal) && f.StageQualifier == "kernel")
			?? program.EntryPoints.FirstOrDefault(f => f.StageQualifier == "kernel")
			?? throw new MetalProgramException("The program has no kernel function.");

		MslStageContext context = new(program, ShaderType.None);
		context.IsKernel = true;
		MetalStageTranslation result = new(ShaderType.None);
		// Kernels use the read-write resources of Shader Model 5.
		context.RequiresShaderModel5 = true;
		DefineGlobals(context, program);

		context.PushScope();
		ReadParameters(context, result, entry, string.Empty, parameters);
		MslType returnType = context.ResolveType(entry.ReturnType);
		if (returnType.Kind != MslTypeKind.Void)
		{
			context.ReportUnsupported($"kernel returning {entry.ReturnType}");
		}
		TranslateBody(context, result, entry, returnType);
		return result;
	}
}
