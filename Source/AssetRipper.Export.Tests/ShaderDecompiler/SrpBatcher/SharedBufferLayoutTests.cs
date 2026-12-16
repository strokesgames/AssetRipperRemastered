using AssetRipper.Primitives;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.SrpBatcher;

/// <summary>
/// Tests for declaring <c>UnityPerMaterial</c> and <c>UnityPerDraw</c> the same way in every pass of a sub-shader.
/// </summary>
internal class SharedBufferLayoutTests
{
	/// <summary>
	/// A lit pass: reads the base color, the smoothness, the tiling and both object matrices.
	/// </summary>
	private const string LitPass = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; float4 unity_LODFade; float4 unity_WorldTransformParams; };
		cbuffer UnityPerMaterial { float4 _BaseMap_ST; float4 _BaseColor; float _Cutoff; float _Smoothness; };
		struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
		struct v2f { float4 pos : SV_POSITION; float3 normal : TEXCOORD0; float2 uv : TEXCOORD1; };
		v2f vert(appdata v)
		{
			v2f o;
			o.pos = mul(unity_ObjectToWorld, v.vertex);
			o.normal = mul((float3x3)unity_WorldToObject, v.normal);
			o.uv = v.uv * _BaseMap_ST.xy + _BaseMap_ST.zw;
			return o;
		}
		float4 frag(v2f i) : SV_Target { return _BaseColor * saturate(i.normal.y) * _Smoothness; }
		""";

	/// <summary>
	/// A shadow pass of the same shader: reads only the alpha clip threshold and the object to world matrix.
	/// </summary>
	private const string ShadowPass = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; float4 unity_LODFade; float4 unity_WorldTransformParams; };
		cbuffer UnityPerMaterial { float4 _BaseMap_ST; float4 _BaseColor; float _Cutoff; float _Smoothness; };
		struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
		struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
		v2f vert(appdata v) { v2f o; o.pos = mul(unity_ObjectToWorld, v.vertex); o.uv = v.uv; return o; }
		float4 frag(v2f i) : SV_Target { clip(i.uv.x - _Cutoff); return 0; }
		""";

	/// <summary>
	/// A pass that reads no material property.
	/// </summary>
	private const string DepthPass = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; float4 unity_LODFade; float4 unity_WorldTransformParams; };
		float4 vert(float4 vertex : POSITION) : SV_POSITION { return mul(unity_ObjectToWorld, vertex); }
		float4 frag() : SV_Target { return 0; }
		""";

	/// <summary>
	/// A pass that reads a material property named like a keyword of another pass.
	/// </summary>
	private const string DetailPass = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float _DETAIL; };
		float4 vert(float4 vertex : POSITION) : SV_POSITION { return vertex; }
		float4 frag() : SV_Target { return _BaseColor * _DETAIL; }
		""";

	/// <summary>
	/// A pass of the same shader with the keyword <c>_DETAIL</c>, which reads only the base color.
	/// </summary>
	private const string DetailKeywordPass = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float4 _Unused; };
		float4 vert(float4 vertex : POSITION) : SV_POSITION { return vertex; }
		#if defined(_DETAIL)
		float4 frag() : SV_Target { return _BaseColor * 2; }
		#else
		float4 frag() : SV_Target { return _BaseColor; }
		#endif
		""";

	[Test]
	public async Task SubShaderLayoutHoldsTheMembersOfEveryPass()
	{
		SubShaderBufferLayouts layouts = SubShaderBufferLayouts.Create(
		[
			CreateBuffer("UnityPerMaterial", 48, ("_BaseColor", 16, 4)),
			CreateBuffer("UnityPerMaterial", 48, ("_Cutoff", 32, 1)),
			CreateBuffer("$Globals", 16, ("_Time", 0, 4)),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(layouts.Layouts.Keys).IsEquivalentTo(new[] { "UnityPerMaterial" });
			await Assert.That(layouts.Layouts["UnityPerMaterial"].Fields.Select(f => f.Name)).IsEquivalentTo(new[] { "_BaseColor", "_Cutoff" });
			await Assert.That(layouts.Layouts["UnityPerMaterial"].Size).IsEqualTo(48);
		}
	}

	[Test]
	public async Task MemberAtTwoOffsetsLeavesTheBufferToEachPass()
	{
		SubShaderBufferLayouts layouts = SubShaderBufferLayouts.Create(
		[
			CreateBuffer("UnityPerMaterial", 48, ("_BaseColor", 16, 4)),
			CreateBuffer("UnityPerMaterial", 48, ("_BaseColor", 0, 4)),
		]);

		await Assert.That(layouts.Layouts.ContainsKey("UnityPerMaterial")).IsFalse();
	}

	[Test]
	public async Task BufferWithTwoSizesIsLeftToEachPass()
	{
		// The original was not SRP Batcher compatible, so the passes keep their own sizes.
		SubShaderBufferLayouts layouts = SubShaderBufferLayouts.Create(
		[
			CreateBuffer("UnityPerMaterial", 48, ("_BaseColor", 16, 4)),
			CreateBuffer("UnityPerMaterial", 64, ("_BaseColor", 16, 4)),
		]);

		await Assert.That(layouts.Layouts.ContainsKey("UnityPerMaterial")).IsFalse();
	}

	[Test]
	public async Task BufferWithStructsIsLeftToEachPass()
	{
		ConstantBuffer withStruct = CreateBuffer("UnityPerDraw", 128, ("unity_LODFade", 0, 4));
		withStruct.Structs.Add(new StructParameter("unity_Builtins0Array", 16, 2, 64, []));
		SubShaderBufferLayouts layouts = SubShaderBufferLayouts.Create([withStruct, CreateBuffer("UnityPerDraw", 128, ("unity_LODFade", 0, 4))]);

		await Assert.That(layouts.Layouts.ContainsKey("UnityPerDraw")).IsFalse();
	}

	[Test]
	public async Task PassDeclaresTheMembersOtherPassesUse()
	{
		HlslDeclarationBuilder builder = new([[CreateStage(CreateBuffer("UnityPerMaterial", 64, ("_Cutoff", 52, 1)))]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 64, ("_BaseMap_ST", 0, 4), ("_BaseColor", 16, 4), ("_Cutoff", 52, 1))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseMap_ST;\n\tfloat4 _BaseColor;\n\tfloat4 _UnityPerMaterialPadding32;\n\tfloat _UnityPerMaterialPadding48;\n\tfloat _Cutoff;\n");
			await Assert.That(builder.SharedLayoutExtraMembers["UnityPerMaterial"]).IsEquivalentTo(new[] { "_BaseMap_ST", "_BaseColor" });
		}
	}

	[Test]
	public async Task ExtraMemberDeclaredElsewhereKeepsItsPadding()
	{
		// Another declaration of the pass has the name: a second one would not compile.
		HlslDeclarationBuilder.Stage stage = CreateStage(CreateBuffer("UnityPerMaterial", 64, ("_Cutoff", 52, 1)), CreateBuffer("$Globals", 16, ("_BaseColor", 0, 4)));
		HlslDeclarationBuilder builder = new([[stage]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 64, ("_BaseMap_ST", 0, 4), ("_BaseColor", 16, 4), ("_Cutoff", 52, 1))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("\tfloat4 _BaseMap_ST;\n\tfloat4 _UnityPerMaterialPadding16[2];\n");
			await Assert.That(builder.SharedLayoutExtraMembers["UnityPerMaterial"]).IsEquivalentTo(new[] { "_BaseMap_ST" });
		}
	}

	[Test]
	public async Task ExtraMemberNamedLikeAnIdentifierOfTheCodeKeepsItsPadding()
	{
		HlslDeclarationBuilder builder = new([[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_Cutoff", 16, 1)))]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_Glossiness", 0, 1), ("_Cutoff", 16, 1))), ["float _Glossiness = 0.5;"]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("_Glossiness");
			await Assert.That(builder.SharedLayoutExtraMembers["UnityPerMaterial"]).IsEmpty();
		}
	}

	[Test]
	public async Task ExtraMemberNamedLikeAKeywordOfThePassKeepsItsPadding()
	{
		// Unity defines the keyword as a macro, which would turn the member's name into a number.
		HlslDeclarationBuilder builder = new([[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4)))]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_DETAIL", 16, 1))), []);
		builder.SetKeywords(["_DETAIL"]);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("_DETAIL");
			await Assert.That(builder.SharedLayoutExtraMembers["UnityPerMaterial"]).IsEmpty();
		}
	}

	[Test]
	public async Task VariantThatDeclaresAMemberNameElsewhereGoesWithoutTheBuffer()
	{
		// The first variant reads _X from the material buffer, the second as a global: the second cannot declare the buffer too.
		HlslDeclarationBuilder builder = new(
		[
			[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_X", 16, 4)))],
			[CreateStage(CreateBuffer("$Globals", 16, ("_X", 0, 4)))],
		]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_X", 16, 4))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("UnityPerMaterial");
			await Assert.That(builder.VariantDeclarations[0]).Contains("cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n\tfloat4 _X;\n};");
			await Assert.That(builder.VariantDeclarations[1]).DoesNotContain("UnityPerMaterial");
			await Assert.That(builder.VariantDeclarations[1]).Contains("float4 _X;");
		}
		string source = $$"""
			{{builder.GlobalDeclarations}}
			#if defined(SECOND)
			{{builder.VariantDeclarations[1]}}
			float4 frag() : SV_Target { return _X; }
			#else
			{{builder.VariantDeclarations[0]}}
			float4 frag() : SV_Target { return _BaseColor + _X; }
			#endif
			""";
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		D3DCompileResult first = D3DShaderCompiler.Compile(source, "frag", "ps_5_0", []);
		D3DCompileResult second = D3DShaderCompiler.Compile(source, "frag", "ps_5_0", ["SECOND"]);
		using (Assert.Multiple())
		{
			await Assert.That(first.Success).IsTrue().Because(first.Messages);
			await Assert.That(second.Success).IsTrue().Because(second.Messages);
		}
	}

	[Test]
	public async Task PassWithoutTheMaterialBufferDeclaresIt()
	{
		HlslDeclarationBuilder builder = new([[new HlslDeclarationBuilder.Stage(new UShaderProgram(), new ShaderParameters())]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_Cutoff", 16, 1)), CreateBuffer("UnityPerDraw", 64, ("unity_ObjectToWorld", 0, 16))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n\tfloat _Cutoff;\n};");
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("UnityPerDraw").Because("only the material buffer is declared in passes that do not use it");
		}
	}

	[Test]
	public async Task LayoutThatDoesNotHoldTheProgramsMembersIsNotUsed()
	{
		HlslDeclarationBuilder builder = new([[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_Cutoff", 20, 1)))]]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_Cutoff", 16, 1))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).DoesNotContain("_BaseColor");
			await Assert.That(builder.GlobalDeclarations).Contains("float _Cutoff;");
			await Assert.That(builder.SharedLayoutExtraMembers.ContainsKey("UnityPerMaterial")).IsFalse();
		}
	}

	[Test]
	public async Task VariantsThatDeclaredTheBufferDifferentlyShareOneDeclaration()
	{
		HlslDeclarationBuilder builder = new(
		[
			[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4)))],
			[CreateStage(CreateBuffer("UnityPerMaterial", 32, ("_Cutoff", 16, 1)))],
		]);
		builder.SetSharedLayouts(CreateShared(CreateBuffer("UnityPerMaterial", 32, ("_BaseColor", 0, 4), ("_Cutoff", 16, 1))), []);
		builder.Build(0);

		using (Assert.Multiple())
		{
			await Assert.That(builder.GlobalDeclarations).Contains("cbuffer UnityPerMaterial\n{\n\tfloat4 _BaseColor;\n\tfloat _Cutoff;\n};");
			await Assert.That(builder.VariantDeclarations[0]).DoesNotContain("UnityPerMaterial");
			await Assert.That(builder.VariantDeclarations[1]).DoesNotContain("UnityPerMaterial");
		}
	}

	[Test]
	public async Task EveryPassDeclaresTheSameMaterialAndPerDrawBuffers()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(LitPass, ShadowPass, DepthPass);
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		List<string> programs = result.Passes.Select(p => p.HlslProgram).ToList();
		DeclarationComparison perMaterial = SrpBatcherCheck.CompareDeclarations(programs, SrpBatcherCheck.PerMaterialBuffer);
		DeclarationComparison perDraw = SrpBatcherCheck.CompareDeclarations(programs, SrpBatcherCheck.PerDrawBuffer);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(perMaterial.IdenticalInEveryPass).IsTrue().Because(string.Join("\n----\n", programs));
			await Assert.That(perDraw.IdenticalInEveryPass).IsTrue().Because(string.Join("\n----\n", programs));
			await Assert.That(SrpBatcherCheck.FindDeclarations(programs[1], SrpBatcherCheck.PerMaterialBuffer)[0]).IsEqualTo("float4 _BaseMap_ST;\nfloat4 _BaseColor;\nfloat _Cutoff;\nfloat _Smoothness;");
		}
	}

	[Test]
	public async Task WithoutSharedLayoutsEachPassDeclaresItsOwnMembers()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(LitPass, ShadowPass, DepthPass);
		ShaderDecompilerOptions options = new();
		options.ShareSubShaderBufferLayouts = false;
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader, options);
		DeclarationComparison perMaterial = SrpBatcherCheck.CompareDeclarations(result.Passes.Select(p => p.HlslProgram), SrpBatcherCheck.PerMaterialBuffer);

		using (Assert.Multiple())
		{
			await Assert.That(perMaterial.Identical).IsFalse();
			await Assert.That(perMaterial.DeclaringPasses).IsEqualTo(2);
		}
	}

	[Test]
	public async Task SharedLayoutsCompileToTheSameCodeAndTheOriginalInterface()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(LitPass, ShadowPass, DepthPass);
		ShaderDecompilerOptions shared = new();
		shared.KeepOriginalPrograms = true;
		ShaderDecompilerOptions own = new();
		own.ShareSubShaderBufferLayouts = false;
		ShaderDecompilationResult sharedResult = ShaderDecompilation.Decompile(shader, shared);
		ShaderDecompilationResult ownResult = ShaderDecompilation.Decompile(shader, own);

		for (int i = 0; i < sharedResult.Passes.Count; i++)
		{
			PassReport pass = sharedResult.Passes[i];
			foreach (StageReport stage in pass.Variants[0].Stages)
			{
				D3DCompileResult withShared = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, []);
				D3DCompileResult withOwn = D3DShaderCompiler.Compile(ownResult.Passes[i].HlslProgram, stage.EntryPoint, stage.Profile, []);
				await Assert.That(withShared.Success).IsTrue().Because(withShared.Messages);
				ProgramMatch? match = ProgramComparer.Compare(stage, withShared.Bytecode);
				using (Assert.Multiple())
				{
					await Assert.That(match?.InterfaceMatches).IsTrue().Because(string.Join("; ", match?.Mismatches ?? []));
					await Assert.That(GetCode(withShared.Bytecode)).IsEquivalentTo(GetCode(withOwn.Bytecode)).Because($"pass {i} {stage.Stage}: the extra members change no instruction");
				}
			}
		}
	}

	[Test]
	public async Task PassWithAKeywordNamedLikeAMemberOfAnotherPassStillCompiles()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(new UnityVersion(2022, 3, 62), null, null, (DetailPass, [[]]), (DetailKeywordPass, [[], ["_DETAIL"]]));
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		PassReport keywordPass = result.Passes[1];
		StageReport fragment = keywordPass.Variants.First(v => v.Keywords.Contains("_DETAIL")).Stages.First(s => s.Profile.StartsWith("ps_", StringComparison.Ordinal));
		D3DCompileResult compiled = D3DShaderCompiler.Compile(keywordPass.HlslProgram, fragment.EntryPoint, fragment.Profile, ["_DETAIL"]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Passes[0].HlslProgram).Contains("float _DETAIL;");
			await Assert.That(keywordPass.HlslProgram).DoesNotContain("float _DETAIL;");
			await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
		}
	}

	[Test]
	public async Task RecompiledPassesFollowTheSrpBatcherBufferRules()
	{
		IShader shader = SrpBatcherShaderBuilder.CreateShader(LitPass, ShadowPass, DepthPass);
		ShaderDecompilationResult result = ShaderDecompilation.Decompile(shader);
		List<IReadOnlyList<ReflectedConstantBuffer>> programs = [];
		foreach (PassReport pass in result.Passes)
		{
			foreach (StageReport stage in pass.Variants[0].Stages)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(pass.HlslProgram, stage.EntryPoint, stage.Profile, []);
				programs.Add(SrpBatcherCheck.Reflect(compiled.Bytecode));
			}
		}
		HashSet<string> properties = new(["_BaseColor", "_Cutoff", "_Smoothness", "_BaseMap_ST"], StringComparer.Ordinal);

		using (Assert.Multiple())
		{
			await Assert.That(SrpBatcherCheck.Evaluate(programs, properties)).IsNull();
			await Assert.That(programs.SelectMany(p => p).Where(b => b.Name == SrpBatcherCheck.PerMaterialBuffer).Select(b => b.Size).Distinct()).IsEquivalentTo(new[] { 48 });
		}
	}

	private static byte[] GetCode(byte[] bytecode)
	{
		return DxbcContainer.Parse(bytecode).Chunks.First(c => c.Name is "SHEX" or "SHDR").Data;
	}

	private static SubShaderBufferLayouts CreateShared(params ConstantBuffer[] buffers)
	{
		return SubShaderBufferLayouts.Create(buffers);
	}

	private static HlslDeclarationBuilder.Stage CreateStage(params ConstantBuffer[] buffers)
	{
		ShaderParameters parameters = new();
		UShaderProgram program = new();
		for (int i = 0; i < buffers.Length; i++)
		{
			parameters.ConstantBuffers.Add(buffers[i]);
			parameters.ConstantBufferBindings.Add(new BufferBinding(buffers[i].Name, i, 0));
			program.ConstantBufferSizes[i] = (buffers[i].Size + 15) / 16;
		}
		return new HlslDeclarationBuilder.Stage(program, parameters);
	}

	/// <summary>
	/// A buffer of float vectors (or one float4x4 for 16 components), each given as name, offset and component count.
	/// </summary>
	private static ConstantBuffer CreateBuffer(string name, int size, params (string Name, int Offset, int Components)[] members)
	{
		List<ConstantBufferParameter> parameters = [];
		foreach ((string memberName, int offset, int components) in members)
		{
			parameters.Add(components == 16
				? new ConstantBufferParameter(memberName, ShaderParamType.Float, 4, 4, true, 0, offset)
				: new ConstantBufferParameter(memberName, ShaderParamType.Float, 1, components, false, 0, offset));
		}
		return new ConstantBuffer(name, size, false, parameters, []);
	}
}
