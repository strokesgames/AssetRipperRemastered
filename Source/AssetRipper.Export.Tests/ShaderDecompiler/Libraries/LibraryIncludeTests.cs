using AssetRipper.Export.Tests.ShaderDecompiler.SrpBatcher;
using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Hlsl.Libraries;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Tests for including a Unity shader library instead of declaring what it declares.
/// </summary>
internal class LibraryIncludeTests
{
	/// <summary>
	/// A small library: two globals, a per-draw buffer, a texture and its sampler.
	/// </summary>
	private static readonly ShaderLibrary Library = new("Test/Library.hlsl", """
		cbuffer $Globals 32
		0 float4 _Time
		16 float4 _ProjectionParams
		cbuffer UnityPerDraw 128
		0 float4x4 unity_ObjectToWorld
		64 float4x4 unity_WorldToObject
		resource TextureCube unity_SpecCube0
		sampler SamplerState samplerunity_SpecCube0
		""", "INSTANCING_ON", "TransformObjectToWorld real _FOG_FRAGMENT");

	[Test]
	public async Task LibraryLayoutIsRead()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Library.Globals.Size).IsEqualTo(32);
			await Assert.That(Library.Globals.Find("_ProjectionParams")?.Offset).IsEqualTo(16);
			await Assert.That(Library.Buffers.Select(b => b.Name)).IsEquivalentTo(new[] { "UnityPerDraw" });
			await Assert.That(Library.Buffers[0].Find("unity_WorldToObject")?.Declaration).IsEqualTo("float4x4 unity_WorldToObject");
			await Assert.That(Library.Resources.Select(r => (r.Name, r.Type, r.IsSampler))).IsEquivalentTo(new[] { ("unity_SpecCube0", "TextureCube", false), ("samplerunity_SpecCube0", "SamplerState", true) });
			await Assert.That(Library.Names.Contains("unity_ObjectToWorld")).IsTrue();
			await Assert.That(Library.Identifiers.Contains("TransformObjectToWorld")).IsTrue();
			await Assert.That(Library.Keywords.Contains("INSTANCING_ON")).IsTrue();
		}
	}

	[Test]
	public async Task MemberDeclarationsWithTheSameLayoutAreEqual()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ShaderMemberDeclaration.Parse("half4 unity_LightData") with { Name = "x" }).IsEqualTo(ShaderMemberDeclaration.Parse("float4 x;"));
			await Assert.That(ShaderMemberDeclaration.Parse("float4 unity_LightIndices[2]").ArraySize).IsEqualTo(2);
			await Assert.That(ShaderMemberDeclaration.Parse("float3x4 m").Rows).IsEqualTo(3);
			await Assert.That(ShaderMemberDeclaration.Parse("float4x4 m") with { Name = "n" }).IsNotEqualTo(ShaderMemberDeclaration.Parse("float4 n[4]"));
			await Assert.That(ShaderMemberDeclaration.TryParse("Texture2D t")).IsNull();
		}
	}

	[Test]
	public async Task PassIncludesTheLibraryAndDeclaresOnlyItsOwnGlobalsAfterTheLibrarys()
	{
		HlslDeclarationBuilder builder = Build(
			[Stage(("$Globals", 0, 64, [("_Time", 0, 4), ("_Color", 48, 4)]), ("UnityPerDraw", 1, 128, [("unity_ObjectToWorld", 0, 16)]), ("UnityPerMaterial", 2, 16, [("_Cutoff", 0, 1)]))],
			["float4 x = _Time * _Color;"]);

		using (Assert.Multiple())
		{
			await Assert.That(builder.LibraryRejection).IsNull();
			await Assert.That(builder.IncludedLibrary).IsSameReferenceAs(Library);
			await Assert.That(builder.GlobalDeclarations).StartsWith("#include \"Test/Library.hlsl\"\nfloat4 _GlobalsPadding32;\nfloat4 _Color;\ncbuffer UnityPerMaterial\n");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("UnityPerDraw");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("_Time");
		}
	}

	[Test]
	public async Task BufferWithAnotherLayoutThanTheLibrarysIsDeclared()
	{
		HlslDeclarationBuilder builder = Build([Stage(("UnityPerDraw", 0, 128, [("unity_WorldToObject", 0, 16)]))], []);

		using (Assert.Multiple())
		{
			await Assert.That(builder.IncludedLibrary).IsNull();
			await Assert.That(builder.LibraryRejection).IsEqualTo("UnityPerDraw.unity_WorldToObject is not declared the same way in the library.");
			await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityPerDraw");
		}
	}

	[Test]
	public async Task GlobalBeforeTheLibrarysGlobalsIsDeclared()
	{
		// The original source declared this global before it included the library, which an include cannot reproduce.
		HlslDeclarationBuilder builder = Build([Stage(("$Globals", 0, 48, [("_Color", 0, 4), ("_ProjectionParams", 16, 4)]))], []);

		await Assert.That(builder.LibraryRejection).IsEqualTo("The global _Color is among the library's globals.");
	}

	[Test]
	public async Task CodeThatUsesANameTheLibraryDefinesIsNotIncluded()
	{
		HlslDeclarationBuilder builder = Build([Stage(("UnityPerDraw", 0, 128, [("unity_ObjectToWorld", 0, 16)]))], ["real x = 1;"]);

		await Assert.That(builder.LibraryRejection).IsEqualTo("real is a name the library defines.");
	}

	[Test]
	public async Task BufferThatWouldMoveToAnotherRegisterIsNotIncluded()
	{
		// The original bound the pass's own buffer before the library's, so the library was not included first.
		HlslDeclarationBuilder builder = Build([Stage(("UnityPerMaterial", 0, 16, [("_Cutoff", 0, 1)]), ("UnityPerDraw", 1, 128, [("unity_ObjectToWorld", 0, 16)]))], []);

		await Assert.That(builder.LibraryRejection).IsEqualTo("cbuffer:UnityPerDraw would move from register 1 to 0.");
	}

	[Test]
	public async Task PassThatUsesNothingFromTheLibraryDeclaresEverything()
	{
		HlslDeclarationBuilder builder = Build([Stage(("UnityPerMaterial", 0, 16, [("_Cutoff", 0, 1)]))], []);

		using (Assert.Multiple())
		{
			await Assert.That(builder.LibraryRejection).IsEqualTo("The pass uses nothing the library declares.");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("#include");
		}
	}

	[Test]
	public async Task KeywordThatChangesTheLibraryKeepsItOut()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ShaderLibraryCatalog.AllowsKeywords(Library, ["_ALPHATEST_ON"])).IsTrue();
			await Assert.That(ShaderLibraryCatalog.AllowsKeywords(Library, ["_ALPHATEST_ON", "INSTANCING_ON"])).IsFalse();
		}
	}

	[Test]
	public async Task KeywordNamedLikeANameOfTheLibraryKeepsItOut()
	{
		// Unity defines the keywords before the include, and a library macro with a keyword's name would also change which
		// variant the selection after the include picks.
		List<HlslDeclarationBuilder.Stage> stages = [Stage(("UnityPerDraw", 0, 128, [("unity_ObjectToWorld", 0, 16)]))];
		HlslDeclarationBuilder macro = Build(stages, [], "_FOG_FRAGMENT");
		HlslDeclarationBuilder variable = Build(stages, [], "_ProjectionParams");
		HlslDeclarationBuilder other = Build(stages, [], "_ALPHATEST_ON");

		using (Assert.Multiple())
		{
			await Assert.That(macro.LibraryRejection).IsEqualTo("The keyword _FOG_FRAGMENT is a name the library defines.");
			await Assert.That(macro.GlobalDeclarations).DoesNotContain("#include");
			await Assert.That(macro.GlobalDeclarations).Contains("cbuffer UnityPerDraw");
			await Assert.That(variable.LibraryRejection).IsEqualTo("The keyword _ProjectionParams is a name the library defines.");
			await Assert.That(other.IncludedLibrary).IsSameReferenceAs(Library);
		}
	}

	[Test]
	public async Task PassWithAKeywordNamedLikeALibraryMacroDeclaresEverything()
	{
		UnityVersion version = new(6000, 0, 79);
		ShaderDecompilerOptions options = new();
		options.LibraryIncludes = true;
		IShader plain = SrpBatcherShaderBuilder.CreateShader(version, null, null, (PlainPass, [[], ["_DETAIL"]]));
		IShader macro = SrpBatcherShaderBuilder.CreateShader(version, null, null, (PlainPass, [[], ["LIGHTMAP_OFF"]]));

		string plainProgram = ShaderDecompilation.Decompile(plain, options).Passes[0].HlslProgram;
		string macroProgram = ShaderDecompilation.Decompile(macro, options).Passes[0].HlslProgram;

		using (Assert.Multiple())
		{
			await Assert.That(ShaderLibraryCatalog.BuiltInVariables6000.Identifiers.Contains("LIGHTMAP_OFF")).IsTrue();
			await Assert.That(plainProgram).Contains($"#include \"{ShaderLibraryTablesTests.BuiltInVariables}\"").Because(plainProgram);
			await Assert.That(macroProgram).DoesNotContain("#include").Because(macroProgram);
			await Assert.That(macroProgram).Contains("cbuffer UnityPerDraw");
		}
	}

	[Test]
	public async Task SharedLayoutMemberNamedLikeALibraryVariableKeepsTheLibraryOut()
	{
		// Another pass reads _ProjectionParams from the material buffer, so this pass declares it there as well.
		SubShaderBufferLayouts layouts = SubShaderBufferLayouts.Create([CreateBuffer("UnityPerMaterial", 32, [("_Color", 0, 4), ("_ProjectionParams", 16, 4)])]);
		HlslDeclarationBuilder builder = BuildVariants(
			[[Stage(("$Globals", 0, 32, [("_Time", 0, 4)]), ("UnityPerMaterial", 1, 32, [("_Color", 0, 4)]))]],
			layouts,
			["float4 x = _Time * _Color;"]);

		using (Assert.Multiple())
		{
			await Assert.That(builder.SharedLayoutExtraMembers["UnityPerMaterial"]).IsEquivalentTo(new[] { "_ProjectionParams" });
			await Assert.That(builder.LibraryRejection).IsEqualTo("_ProjectionParams is declared by the pass and by the library.");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("#include");
		}
	}

	[Test]
	public async Task NameAVariantDeclaresItselfKeepsTheLibraryOutEvenWhenAnotherVariantReadsItFromTheLibrary()
	{
		// After the include, the second variant would declare _ProjectionParams a second time.
		HlslDeclarationBuilder builder = BuildVariants(
		[
			[Stage(("$Globals", 0, 32, [("_Time", 0, 4), ("_ProjectionParams", 16, 4)]))],
			[Stage(("$Globals", 0, 32, [("_Time", 0, 4)]), ("Custom", 1, 16, [("_ProjectionParams", 0, 4)]))],
		], null, []);

		using (Assert.Multiple())
		{
			await Assert.That(builder.LibraryRejection).IsEqualTo("_ProjectionParams is declared by the pass and by the library.");
			await Assert.That(builder.IncludedLibrary).IsNull();
		}
	}

	[Test]
	public async Task GeneratedTablesDescribeTheUnity6Libraries()
	{
		ShaderLibrary universal = ShaderLibraryCatalog.UniversalCore17;
		ShaderLibrary builtIn = ShaderLibraryCatalog.BuiltInVariables6000;

		using (Assert.Multiple())
		{
			await Assert.That(universal.Include).IsEqualTo(ShaderLibraryTablesTests.UniversalCore);
			await Assert.That(universal.Buffers.First(b => b.Name == "UnityPerDraw").Size).IsEqualTo(720);
			await Assert.That(universal.Globals.Find("_MainLightPosition")?.Offset).IsEqualTo(80);
			await Assert.That(universal.Keywords.Contains("DOTS_INSTANCING_ON")).IsTrue();
			await Assert.That(builtIn.Include).IsEqualTo(ShaderLibraryTablesTests.BuiltInVariables);
			await Assert.That(builtIn.Buffers.Select(b => b.Name)).Contains("UnityPerCamera");
			await Assert.That(builtIn.Globals.Members).IsEmpty();
			await Assert.That(builtIn.Keywords.Contains("UNITY_SINGLE_PASS_STEREO")).IsTrue();
		}
	}

	[Test]
	public async Task LibraryIsChosenByRenderPipelineAndVersion()
	{
		IShader universal = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(6000, 0, 79), null, "UniversalPipeline", PlainPass);
		IShader builtIn = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(6000, 0, 79), null, null, PlainPass);
		IShader older = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(2022, 3, 62), null, "UniversalPipeline", PlainPass);
		IShader highDefinition = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(6000, 0, 79), null, "HDRenderPipeline", PlainPass);

		using (Assert.Multiple())
		{
			await Assert.That(Select(universal)).IsSameReferenceAs(ShaderLibraryCatalog.UniversalCore17);
			await Assert.That(Select(builtIn)).IsSameReferenceAs(ShaderLibraryCatalog.BuiltInVariables6000);
			await Assert.That(Select(older)).IsNull();
			await Assert.That(Select(highDefinition)).IsNull();
		}
	}

	[Test]
	public async Task LibraryIncludesAreOffByDefault()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(6000, 0, 79), null, null, PlainPass);

		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);

		await Assert.That(result.Passes[0].HlslProgram).DoesNotContain("#include");
	}

	/// <summary>
	/// A pass that reads the built-in per-draw and per-camera buffers, as UnityShaderVariables.cginc declares them.
	/// </summary>
	private const string PlainPass = """
		cbuffer UnityPerCamera { float4 _Time; float4 _SinTime; float4 _CosTime; float4 unity_DeltaTime; float3 _WorldSpaceCameraPos; float4 _ProjectionParams; float4 _ScreenParams; float4 _ZBufferParams; float4 unity_OrthoParams; };
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; float4 unity_LODFade; float4 unity_WorldTransformParams; float4 unity_RenderingLayer; };
		cbuffer UnityPerMaterial { float4 _Color; };
		float4 vert(float4 vertex : POSITION) : SV_POSITION { return mul(unity_ObjectToWorld, vertex) + _Time; }
		float4 frag() : SV_Target { return _Color * _ProjectionParams.x; }
		""";

	private static ShaderLibrary? Select(IShader shader)
	{
		return ShaderLibraryCatalog.Select(shader.ParsedForm!.SubShaders[0], shader.ParsedForm.SubShaders[0].Passes[0], shader.Collection.Version);
	}

	private static HlslDeclarationBuilder Build(List<HlslDeclarationBuilder.Stage> stages, IReadOnlyList<string> code, params string[] keywords)
	{
		return BuildVariants([stages], null, code, keywords);
	}

	private static HlslDeclarationBuilder BuildVariants(List<IReadOnlyList<HlslDeclarationBuilder.Stage>> variants, SubShaderBufferLayouts? layouts, IReadOnlyList<string> code, params string[] keywords)
	{
		HlslDeclarationBuilder builder = new(variants);
		builder.SetSharedLayouts(layouts, code);
		builder.SetKeywords(keywords);
		builder.SetLibrary(Library);
		builder.Build(0);
		return builder;
	}

	/// <summary>
	/// A stage with the given buffers: name, register, size and members (name, offset, component count; 16 for a float4x4).
	/// </summary>
	private static HlslDeclarationBuilder.Stage Stage(params (string Name, int Register, int Size, (string Name, int Offset, int Components)[] Members)[] buffers)
	{
		ShaderParameters parameters = new();
		UShaderProgram program = new();
		foreach ((string name, int register, int size, (string Name, int Offset, int Components)[] members) in buffers)
		{
			parameters.ConstantBuffers.Add(CreateBuffer(name, size, members));
			parameters.ConstantBufferBindings.Add(new BufferBinding(name, register, 0));
			program.ConstantBufferSizes[register] = (size + 15) / 16;
		}
		return new HlslDeclarationBuilder.Stage(program, parameters);
	}

	/// <summary>
	/// A buffer with the given members: name, offset and component count (16 for a float4x4).
	/// </summary>
	private static ConstantBuffer CreateBuffer(string name, int size, (string Name, int Offset, int Components)[] members)
	{
		List<ConstantBufferParameter> parameterList = [];
		foreach ((string memberName, int offset, int components) in members)
		{
			parameterList.Add(components == 16
				? new ConstantBufferParameter(memberName, ShaderParamType.Float, 4, 4, true, 0, offset)
				: new ConstantBufferParameter(memberName, ShaderParamType.Float, 1, components, false, 0, offset));
		}
		return new ConstantBuffer(name, size, false, parameterList, []);
	}
}
