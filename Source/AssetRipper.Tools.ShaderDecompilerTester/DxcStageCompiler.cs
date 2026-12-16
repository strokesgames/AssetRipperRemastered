using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The compile check of stages whose original program is DXIL: the decompiled source is compiled with DXC for the original
/// program's profile, and the DXIL it produces is compared with the original DXIL.
/// </summary>
/// <remarks>
/// FXC cannot compile Shader Model 6 functions such as wave operations, and the DXBC it produces cannot be compared with a
/// DXIL original, so with <see cref="TesterOptions.Dxc"/> set these stages are checked with the compiler the original was
/// built with instead. DXC is called without an include handler, so a source that includes Unity's shader libraries is
/// preprocessed with FXC's preprocessor first, with its includes resolved and the defines Unity sets, as the FXC check
/// compiles it.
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
	/// <param name="includes">Resolves the includes of a source that includes Unity's shader libraries, or null.</param>
	public static CompileResult Compile(string source, StageReport stage, string stageName, string entryPoint, IReadOnlyList<string> defines, UnityIncludeResolver? includes = null)
	{
		string profile = DxilProgramComparer.GetProfile(stage.GetOriginalProgram()) ?? "unknown";
		(string expanded, IReadOnlyList<string> remaining, string? error) = ExpandIncludes(source, profile, defines, includes);
		if (error is not null)
		{
			return new CompileResult(stageName, profile, false, error, null, CompilerName);
		}
		DxcShaderCompiler.Result result = DxcShaderCompiler.Compile(expanded, entryPoint, profile, remaining);
		ProgramMatch? match = result.Success ? DxilProgramComparer.Compare(stage, result.Program) : null;
		return new CompileResult(stageName, profile, result.Success, result.Messages, match, CompilerName);
	}

	/// <summary>
	/// The program DXC compiles one stage to, or empty when it does not compile.
	/// </summary>
	public static byte[] CompileProgram(string source, string entryPoint, string profile, IReadOnlyList<string> defines, UnityIncludeResolver? includes = null)
	{
		(string expanded, IReadOnlyList<string> remaining, string? error) = ExpandIncludes(source, profile, defines, includes);
		return error is null ? DxcShaderCompiler.Compile(expanded, entryPoint, profile, remaining).Program : [];
	}

	/// <summary>
	/// The source and defines DXC compiles: <paramref name="source"/> itself, or, when it includes a file and
	/// <paramref name="includes"/> is set, the preprocessed source, which needs no defines.
	/// </summary>
	/// <returns>The source, the defines and null, or the preprocessor's messages when preprocessing fails.</returns>
	internal static (string Source, IReadOnlyList<string> Defines, string? Error) ExpandIncludes(string source, string profile, IReadOnlyList<string> defines, UnityIncludeResolver? includes)
	{
		if (includes is null || !source.Contains("#include \"", StringComparison.Ordinal))
		{
			return (source, defines, null);
		}
		D3DCompileResult preprocessed = D3DShaderCompiler.Preprocess(source, UnityIncludeResolver.GetDirect3D11Defines(profile, defines), includes.Resolve);
		return preprocessed.Success
			? (Encoding.UTF8.GetString(preprocessed.Bytecode), [], null)
			: (source, defines, preprocessed.Messages);
	}
}
