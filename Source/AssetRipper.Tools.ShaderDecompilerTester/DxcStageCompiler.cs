using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The compile check of stages whose original program is DXIL: the decompiled source is compiled with DXC for the original
/// program's profile, and the DXIL it produces is compared with the original DXIL.
/// </summary>
/// <remarks>
/// FXC cannot compile Shader Model 6 functions such as wave operations, and the DXBC it produces cannot be compared with a
/// DXIL original, so with <see cref="TesterOptions.Dxc"/> set these stages are checked with the compiler the original was
/// built with instead.
/// </remarks>
internal static class DxcStageCompiler
{
	/// <summary>
	/// The compiler name recorded for stages this class compiles.
	/// </summary>
	public const string CompilerName = "DXC";

	/// <summary>
	/// Whether <paramref name="stage"/> was decompiled from a DXIL program and DXC is available to check it.
	/// </summary>
	public static bool Applies(StageReport? stage)
	{
		return stage is not null && DxilProgramComparer.IsDxil(stage.GetOriginalProgram()) && DxcShaderCompiler.IsAvailable;
	}

	/// <summary>
	/// Compiles one stage of <paramref name="source"/> with DXC and compares it with the stage's original DXIL program.
	/// </summary>
	/// <param name="source">The decompiled HLSL.</param>
	/// <param name="stage">The stage, decompiled with its original program kept.</param>
	/// <param name="stageName">The stage name of the compile result, such as vertex or compute.</param>
	/// <param name="entryPoint">The entry function.</param>
	/// <param name="defines">The keywords and macros of the variant.</param>
	public static CompileResult Compile(string source, StageReport stage, string stageName, string entryPoint, IReadOnlyList<string> defines)
	{
		string profile = DxilProgramComparer.GetProfile(stage.GetOriginalProgram()) ?? "unknown";
		DxcShaderCompiler.Result result = DxcShaderCompiler.Compile(source, entryPoint, profile, defines);
		ProgramMatch? match = result.Success ? DxilProgramComparer.Compare(stage, result.Program) : null;
		return new CompileResult(stageName, profile, result.Success, result.Messages, match, CompilerName);
	}

	/// <summary>
	/// The program DXC compiles one stage to, or empty when it does not compile.
	/// </summary>
	public static byte[] CompileProgram(string source, string entryPoint, string profile, IReadOnlyList<string> defines)
	{
		return DxcShaderCompiler.Compile(source, entryPoint, profile, defines).Program;
	}
}
