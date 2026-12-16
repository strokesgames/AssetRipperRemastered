using AssetRipper.Export.Tests.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.Tools.ShaderDecompilerTester;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Tests for the tester's DXC check of passes that include Unity's shader libraries (<c>--dxc</c> with
/// <c>--library-includes</c>).
/// </summary>
internal class DxcLibraryIncludeTests
{
	/// <summary>
	/// A library with a function-like macro without parameters, which FXC's preprocessor only accepts after the resolver's
	/// rewrite, as in Unity's libraries.
	/// </summary>
	private const string Library = "#define PopMarker()\nfloat4 _LibraryColor;\nfloat4 GetColor() { PopMarker(); return _LibraryColor; }\n";

	private const string Source = """
		#include "Library.hlsl"
		float4 frag() : SV_Target
		{
		#ifdef _TINT
			return GetColor() * 0.5;
		#else
			return GetColor();
		#endif
		}
		""";

	private const string Original = """
		float4 _LibraryColor;
		float4 frag() : SV_Target
		{
			return _LibraryColor * 0.5;
		}
		""";

	[Test]
	public async Task DxilStageOfAPassThatIncludesALibraryIsCompiledWithTheIncludesResolved()
	{
		Skip.Unless(DxcShaderCompiler.IsAvailable, DxcShaderCompiler.Requirement);
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(DxcLibraryIncludeTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(root);
		try
		{
			File.WriteAllText(Path.Combine(root, "Library.hlsl"), Library);
			UnityIncludeResolver resolver = new([], root);
			StageReport stage = new("Fragment", "DX11PixelSM50", 0);
			stage.OriginalProgram = DxilRoundTrip.CompileDxil(Original, "frag", "ps_6_0");

			CompileResult resolved = DxcStageCompiler.Compile(Source, stage, "fragment", "frag", ["_TINT"], resolver);
			CompileResult unresolved = DxcStageCompiler.Compile(Source, stage, "fragment", "frag", ["_TINT"]);
			byte[] dumped = DxcStageCompiler.CompileProgram(Source, "frag", "ps_6_0", ["_TINT"], resolver);

			using (Assert.Multiple())
			{
				await Assert.That(resolved.Compiler).IsEqualTo(DxcStageCompiler.CompilerName);
				await Assert.That(resolved.Profile).IsEqualTo("ps_6_0");
				await Assert.That(resolved.Success).IsTrue().Because(resolved.Messages);
				await Assert.That(resolved.Match).IsNotNull();
				await Assert.That(resolved.Match!.InterfaceMatches).IsTrue().Because(string.Join("; ", resolved.Match.Mismatches));
				await Assert.That(resolved.Match.OpcodeSimilarity).IsEqualTo(1.0).Because("the variant's keyword selects the original's code");
				await Assert.That(unresolved.Success).IsFalse().Because("DXC itself is called without an include handler");
				await Assert.That(dumped).IsNotEmpty();
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task SourceWithoutIncludesIsCompiledAsItIs()
	{
		UnityIncludeResolver resolver = new([], null);
		IReadOnlyList<string> defines = ["_TINT"];

		(string source, IReadOnlyList<string> remaining, string? error) = DxcStageCompiler.ExpandIncludes(Original, "ps_6_0", defines, resolver);

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo(Original);
			await Assert.That(remaining).IsSameReferenceAs(defines);
			await Assert.That(error).IsNull();
		}
	}
}
