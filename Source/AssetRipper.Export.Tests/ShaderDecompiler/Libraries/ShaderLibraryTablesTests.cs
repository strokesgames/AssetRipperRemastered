using AssetRipper.Export.Tests.ShaderDecompiler.SrpBatcher;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl.Libraries;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Tests against Unity's library sources: the tables match them, and decompiled passes that include them compile to the
/// original programs.
/// </summary>
/// <remarks>
/// Unity's sources are not part of the repository; these tests skip unless the variables of <see cref="UnityLibrarySources"/> are set.
/// </remarks>
internal class ShaderLibraryTablesTests
{
	public const string UniversalCore = "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl";
	public const string BuiltInVariables = "UnityShaderVariables.cginc";

	private static readonly UnityVersion Unity6000 = new(6000, 0, 79);

	/// <summary>
	/// A Universal Render Pipeline pass on Core.hlsl, with a material buffer of its own.
	/// </summary>
	private const string UniversalPass = """
		#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
		CBUFFER_START(UnityPerMaterial)
		float4 _BaseColor;
		float _Cutoff;
		CBUFFER_END
		float4 _Tint;
		struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
		struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
		Varyings vert(Attributes input)
		{
			Varyings output;
			float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
			output.positionCS = TransformWorldToHClip(positionWS);
			output.normalWS = TransformObjectToWorldNormal(input.normalOS);
			return output;
		}
		float4 frag(Varyings input) : SV_Target
		{
			clip(_BaseColor.a - _Cutoff);
			float light = saturate(dot(normalize(input.normalWS), _MainLightPosition.xyz));
			return _BaseColor * _Tint * light * _MainLightColor + _Time.y * 0.01;
		}
		""";

	/// <summary>
	/// A built-in render pipeline pass on UnityShaderVariables.cginc.
	/// </summary>
	private const string BuiltInPass = """
		#include "UnityShaderVariables.cginc"
		float4 _Color;
		float4 vert(float4 vertex : POSITION) : SV_POSITION
		{
			return mul(unity_MatrixVP, mul(unity_ObjectToWorld, vertex));
		}
		float4 frag() : SV_Target
		{
			return _Color * unity_LightColor[0] + _Time.y + unity_AmbientSky + unity_SpecCube0.Sample(samplerunity_SpecCube0, float3(0, 1, 0));
		}
		""";

	[Test]
	[MethodDataSource(nameof(TableNames))]
	public async Task TablesMatchTheLibrarySources(string name)
	{
		UnityIncludeResolver resolver = UnityLibrarySources.CreateResolver();
		(string _, string include, string _) = ShaderLibraryTableGenerator.Libraries.First(l => l.Name == name);
		ShaderLibraryTableBuilder.Table table = ShaderLibraryTableBuilder.Build(include, resolver);
		string layout = (string)typeof(ShaderLibraryTables).GetField($"{name}Layout")!.GetValue(null)!;
		string keywords = (string)typeof(ShaderLibraryTables).GetField($"{name}Keywords")!.GetValue(null)!;
		string identifiers = (string)typeof(ShaderLibraryTables).GetField($"{name}Identifiers")!.GetValue(null)!;

		using (Assert.Multiple())
		{
			await Assert.That(Normalize(layout)).IsEqualTo(Normalize(table.Layout));
			await Assert.That(Normalize(keywords)).IsEqualTo(string.Join(' ', table.Keywords));
			await Assert.That(Normalize(identifiers)).IsEqualTo(string.Join(' ', table.Identifiers));
		}
	}

	public static IEnumerable<string> TableNames()
	{
		return ShaderLibraryTableGenerator.Libraries.Select(l => l.Name);
	}

	[Test]
	public async Task UniversalPassIncludesCoreAndCompilesToTheOriginalProgram()
	{
		UnityIncludeResolver resolver = UnityLibrarySources.CreateResolver();
		IShader shader = SrpBatcherShaderBuilder.CreateShader(Unity6000, resolver, "UniversalPipeline", UniversalPass);

		await AssertIncludedAndUnchanged(shader, resolver, UniversalCore);
	}

	[Test]
	public async Task BuiltInPassIncludesUnityShaderVariablesAndCompilesToTheOriginalProgram()
	{
		UnityIncludeResolver resolver = UnityLibrarySources.CreateResolver();
		IShader shader = SrpBatcherShaderBuilder.CreateShader(Unity6000, resolver, null, BuiltInPass);

		await AssertIncludedAndUnchanged(shader, resolver, BuiltInVariables);
	}

	/// <summary>
	/// Decompiles the shader with and without library includes and checks that the include is written and that every
	/// stage compiles to the original interface and the same code as the self-contained output.
	/// </summary>
	private static async Task AssertIncludedAndUnchanged(IShader shader, UnityIncludeResolver resolver, string include)
	{
		ShaderDecompilerOptions included = new();
		included.LibraryIncludes = true;
		included.KeepOriginalPrograms = true;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, included);
		ShaderDecompilationResult selfContained = ShaderDecompilation.Decompile(shader);
		PassReport pass = result.Passes[0];

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.HlslProgram).Contains($"#include \"{include}\"").Because(pass.HlslProgram);
		}
		foreach (StageReport stage in pass.Variants[0].Stages)
		{
			D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, UnityIncludeResolver.GetDirect3D11Defines(stage.Profile, []), resolver.Resolve);
			D3DCompileResult reference = D3DShaderCompiler.Compile(selfContained.Passes[0].HlslProgram, stage.EntryPoint, stage.Profile, []);
			await Assert.That(compiled.Success).IsTrue().Because($"{compiled.Messages}\n{pass.HlslProgram}");
			ProgramMatch? match = ProgramComparer.Compare(stage, compiled.Bytecode);
			using (Assert.Multiple())
			{
				await Assert.That(match?.InterfaceMatches).IsTrue().Because(string.Join("; ", match?.Mismatches ?? []));
				await Assert.That(GetCode(compiled.Bytecode)).IsEquivalentTo(GetCode(reference.Bytecode)).Because($"{stage.Stage}: the include changes no instruction");
			}
		}
	}

	private static byte[] GetCode(byte[] bytecode)
	{
		return DxbcContainer.Parse(bytecode).Chunks.First(c => c.Name is "SHEX" or "SHDR").Data;
	}

	private static string Normalize(string text)
	{
		return string.Join(' ', text.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
	}
}
