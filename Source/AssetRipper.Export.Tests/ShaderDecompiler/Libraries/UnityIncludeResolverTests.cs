using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Tests for resolving and compiling the includes of Unity shader sources.
/// </summary>
internal class UnityIncludeResolverTests
{
	[Test]
	public async Task PackagePathsResolveToHashedPackageFolders()
	{
		string root = CreateFolder();
		try
		{
			string library = Path.Combine(root, "cache", "com.example.package@0123abcd", "ShaderLibrary");
			Directory.CreateDirectory(library);
			File.WriteAllText(Path.Combine(library, "Core.hlsl"), "float4 _Time;\n");
			File.WriteAllText(Path.Combine(library, "Other.hlsl"), "float4 _Other;\n");
			string cgIncludes = Path.Combine(root, "CGIncludes");
			Directory.CreateDirectory(cgIncludes);
			File.WriteAllText(Path.Combine(cgIncludes, "UnityShaderVariables.cginc"), "float4 _SinTime;\n");
			UnityIncludeResolver resolver = new([Path.Combine(root, "cache")], cgIncludes);
			string? core = resolver.Resolve("Packages/com.example.package/ShaderLibrary/Core.hlsl", null);

			using (Assert.Multiple())
			{
				await Assert.That(core).IsEqualTo(Path.GetFullPath(Path.Combine(library, "Core.hlsl")));
				await Assert.That(resolver.Resolve("Other.hlsl", core)).IsEqualTo(Path.GetFullPath(Path.Combine(library, "Other.hlsl"))).Because("a relative include resolves next to the including file");
				await Assert.That(resolver.Resolve("UnityShaderVariables.cginc", null)).IsEqualTo(Path.GetFullPath(Path.Combine(cgIncludes, "UnityShaderVariables.cginc")));
				await Assert.That(resolver.Resolve("Packages/com.example.missing/Core.hlsl", null)).IsNull();
				await Assert.That(resolver.Resolve("Missing.hlsl", null)).IsNull();
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task SourceWithIncludesCompilesWithTheResolver()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string root = CreateFolder();
		try
		{
			// FXC's preprocessor rejects a function-like macro without parameters, which Unity's libraries use.
			File.WriteAllText(Path.Combine(root, "Library.hlsl"), "#define PopMarker()\n#include \"Nested.hlsl\"\n");
			File.WriteAllText(Path.Combine(root, "Nested.hlsl"), "float4 _Color;\nfloat4 GetColor() { PopMarker(); return _Color; }\n");
			UnityIncludeResolver resolver = new([], root);
			const string source = "#include \"Library.hlsl\"\nfloat4 frag() : SV_Target { return GetColor(); }\n";

			D3DCompileResult compiled = D3DShaderCompiler.Compile(source, "frag", "ps_5_0", UnityIncludeResolver.GetDirect3D11Defines("ps_5_0", ["_KEYWORD"]), resolver.Resolve);
			D3DCompileResult preprocessed = D3DShaderCompiler.Preprocess(source, [], resolver.Resolve);

			using (Assert.Multiple())
			{
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
				await Assert.That(Encoding.UTF8.GetString(preprocessed.Bytecode)).Contains("GetColor").Because("the nested include is part of the preprocessed text");
			}
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task UnityDefinesNameTheStageOfTheProfile()
	{
		List<KeyValuePair<string, string>> vertex = UnityIncludeResolver.GetDirect3D11Defines("vs_5_0", ["FOG_LINEAR"]);
		List<KeyValuePair<string, string>> fragment = UnityIncludeResolver.GetDirect3D11Defines("ps_4_0", []);

		using (Assert.Multiple())
		{
			await Assert.That(vertex.Select(d => d.Key)).Contains("SHADER_STAGE_VERTEX");
			await Assert.That(vertex.Select(d => d.Key)).Contains("FOG_LINEAR");
			await Assert.That(vertex.Select(d => d.Key)).Contains("SHADER_API_D3D11");
			await Assert.That(fragment.Select(d => d.Key)).Contains("SHADER_STAGE_FRAGMENT");
		}
	}

	private static string CreateFolder()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"includes_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		return folder;
	}
}
