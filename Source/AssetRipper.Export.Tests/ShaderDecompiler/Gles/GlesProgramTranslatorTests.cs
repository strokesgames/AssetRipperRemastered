using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for translating whole GLSL programs: entry points, interface structs, built-in variables and textures.
/// </summary>
internal class GlesProgramTranslatorTests
{
	[Test]
	public async Task InterfaceStructsGetSemanticsFromTheVariableNames()
	{
		string vertex = """
			#version 300 es
			in highp vec4 in_POSITION0;
			in highp vec3 in_NORMAL0;
			in highp vec2 in_TEXCOORD0;
			out highp vec2 vs_TEXCOORD0;
			flat out highp uint vs_TEXCOORD3;
			void main()
			{
			    gl_Position = in_POSITION0;
			    vs_TEXCOORD0 = in_TEXCOORD0 + in_NORMAL0.xy;
			    vs_TEXCOORD3 = 3u;
			    return;
			}
			""";
		string fragment = """
			#version 300 es
			precision highp float;
			in highp vec2 vs_TEXCOORD0;
			flat in highp uint vs_TEXCOORD3;
			layout(location = 0) out mediump vec4 SV_Target0;
			void main()
			{
			    SV_Target0 = vec4(vs_TEXCOORD0, float(vs_TEXCOORD3), 1.0);
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct appdata\n{\n\tfloat4 vertex : POSITION;\n\tfloat3 normal : NORMAL;\n\tfloat2 texcoord : TEXCOORD0;\n};");
			await Assert.That(program.Code).Contains("struct v2f\n{\n\tfloat4 position : SV_POSITION;\n\tfloat2 texcoord : TEXCOORD0;\n\tnointerpolation uint texcoord3 : TEXCOORD3;\n};");
			await Assert.That(program.Code).Contains("struct fout\n{\n\tfloat4 target : SV_Target0;\n};");
			await Assert.That(program.Code).Contains("v2f vert(appdata v)");
			await Assert.That(program.Code).Contains("o.position = v.vertex;");
			await Assert.That(program.Code).Contains("fout frag(v2f i)");
			await Assert.That(program.Code).Contains("o.target = float4(i.texcoord, float(i.texcoord3), 1.0);");
			await Assert.That(program.GlslVersion).IsEqualTo("300 es");
		}
	}

	[Test]
	public async Task SystemValuesBecomeParametersAndMembers()
	{
		string vertex = """
			#version 300 es
			out highp vec2 vs_TEXCOORD0;
			void main()
			{
			    vs_TEXCOORD0 = vec2(float(gl_VertexID), float(gl_InstanceID));
			    gl_Position = vec4(vs_TEXCOORD0, 0.0, 1.0);
			    return;
			}
			""";
		string fragment = GlesTestPrograms.FragmentHeader + """

			void main()
			{
			    SV_Target0 = gl_FrontFacing ? gl_FragCoord : vec4(vs_TEXCOORD0, 0.0, 1.0);
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("uint vertexid : SV_VertexID;");
			await Assert.That(program.Code).Contains("uint instanceid : SV_InstanceID;");
			await Assert.That(program.Code).Contains("o.texcoord = float2(float(int(v.vertexid)), float(int(v.instanceid)));");
			await Assert.That(program.Code).Contains("fout frag(v2f i, bool facing : SV_IsFrontFace)");
			await Assert.That(program.Code).Contains("float4 fragCoord = float4(i.position.xyz, 1.0 / i.position.w);");
			await Assert.That(program.Code).Contains("o.target = facing ? fragCoord : float4(i.texcoord, 0.0, 1.0);");
		}
	}

	[Test]
	public async Task TextureFunctionsUseTextureObjectsAndUnitySamplerNames()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			uniform mediump sampler2D _MainTex;
			uniform mediump sampler2DArray _ArrayTex;
			uniform highp sampler2D _CameraDepthTexture;
			uniform float _Bias;
			vec4 u_xlat0;
			ivec2 u_xlati1;
			""", """
			u_xlat0 = texture(_MainTex, vs_TEXCOORD0);
			u_xlat0 += texture(_MainTex, vs_TEXCOORD0, _Bias);
			u_xlat0 += textureLod(_ArrayTex, vec3(vs_TEXCOORD0, 2.0), 0.0);
			u_xlat0 += textureGrad(_MainTex, vs_TEXCOORD0, dFdx(vs_TEXCOORD0), dFdy(vs_TEXCOORD0));
			u_xlati1 = textureSize(_CameraDepthTexture, 0);
			u_xlat0 += texelFetch(_CameraDepthTexture, u_xlati1 / 2, 0);
			SV_Target0 = u_xlat0;
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0 = _MainTex.Sample(sampler_MainTex, i.texcoord);");
			await Assert.That(program.Code).Contains("u_xlat0 += _MainTex.SampleBias(sampler_MainTex, i.texcoord, _Bias);");
			await Assert.That(program.Code).Contains("u_xlat0 += _ArrayTex.SampleLevel(sampler_ArrayTex, float3(i.texcoord, 2.0), 0.0);");
			await Assert.That(program.Code).Contains("u_xlat0 += _MainTex.SampleGrad(sampler_MainTex, i.texcoord, ddx(i.texcoord), ddy(i.texcoord));");
			await Assert.That(program.Code).Contains("u_xlati1 = glsl_textureSize(_CameraDepthTexture, 0);");
			await Assert.That(program.Code).Contains("u_xlat0 += _CameraDepthTexture.Load(int3(u_xlati1 / 2, 0));");
			await Assert.That(source).Contains("Texture2D _MainTex;");
			await Assert.That(source).Contains("Texture2DArray _ArrayTex;");
			await Assert.That(source).Contains("SamplerState sampler_MainTex;");
			await Assert.That(source).Contains("SamplerState sampler_ArrayTex;");
			// A texture that is only fetched needs no sampler.
			await Assert.That(source).DoesNotContain("sampler_CameraDepthTexture");
			await Assert.That(UnitySamplerNameValidator.FindRejectedSamplers(source)).IsEmpty();
		}
	}

	[Test]
	public async Task ComparisonSamplersSampleTheirTextureWithACompareSampler()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			uniform highp sampler2D _ShadowMap;
			uniform highp sampler2DShadow hlslcc_zcmp_ShadowMap;
			vec4 u_xlat0;
			""", """
			vec3 txVec0 = vec3(vs_TEXCOORD0, 0.5);
			u_xlat0.x = texture(hlslcc_zcmp_ShadowMap, txVec0);
			u_xlat0.y = textureLod(hlslcc_zcmp_ShadowMap, txVec0, 0.0);
			u_xlat0.z = texture(_ShadowMap, vs_TEXCOORD0).x;
			SV_Target0 = u_xlat0;
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0.x = _ShadowMap.SampleCmp(sampler_LinearClampCompare, txVec0.xy, txVec0.z);");
			await Assert.That(program.Code).Contains("u_xlat0.y = _ShadowMap.SampleCmpLevelZero(sampler_LinearClampCompare, txVec0.xy, txVec0.z);");
			await Assert.That(program.Code).Contains("u_xlat0.z = _ShadowMap.Sample(sampler_ShadowMap, i.texcoord).x;");
			await Assert.That(program.Declarations.Count(d => d.Kind == HlslDeclarationKind.Texture)).IsEqualTo(1);
			await Assert.That(source).Contains("SamplerComparisonState sampler_LinearClampCompare;");
		}
	}

	[Test]
	public async Task NormalMapSamplesAreConvertedToTheRgbFormGlslExpects()
	{
		// OpenGL ES programs read normal maps as RGB; on Direct3D, Unity stores them in two channels.
		string program = GlesTestPrograms.Fragment("""
			uniform mediump sampler2D _BumpMap;
			uniform mediump sampler2D _MainTex;
			vec3 u_xlat0;
			""", """
			u_xlat0 = texture(_BumpMap, vs_TEXCOORD0).xyz * vec3(2.0) + vec3(-1.0);
			SV_Target0 = vec4(u_xlat0, 1.0) * texture(_MainTex, vs_TEXCOORD0);
			""");

		GlesTranslatedProgram translated = GlesProgramTranslator.Translate(program, program, new GlesTranslationOptions([], ["_BumpMap"]));

		using (Assert.Multiple())
		{
			await Assert.That(translated.Code).Contains("u_xlat0 = glsl_normalMapAsRgb(_BumpMap.Sample(sampler_BumpMap, i.texcoord)).xyz * (float3)2.0 + (float3)-1.0;");
			await Assert.That(translated.Code).Contains("_MainTex.Sample(sampler_MainTex, i.texcoord);");
			await Assert.That(translated.Code).Contains("packed.x *= packed.w;");
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(GlesTestPrograms.ToSource(translated), "frag", "ps_4_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task NormalMapSamplesOfMobileProgramsAlsoKeepXInAlpha()
	{
		// With the DXT5nm-style encoding, mobile programs take x from alpha (UnpackNormalAG) instead of reading RGB.
		string program = GlesTestPrograms.Fragment("""
			uniform mediump sampler2D _BumpMap;
			mediump vec4 u_xlat16_0;
			vec3 u_xlat1;
			""", """
			u_xlat16_0 = texture(_BumpMap, vs_TEXCOORD0);
			u_xlat1.xy = u_xlat16_0.wy * vec2(2.0) + vec2(-1.0);
			u_xlat1.z = sqrt(1.0 - dot(u_xlat1.xy, u_xlat1.xy));
			SV_Target0 = vec4(u_xlat1, 1.0);
			""");

		GlesTranslatedProgram translated = GlesProgramTranslator.Translate(program, program, new GlesTranslationOptions([], ["_BumpMap"], MobileNormalMaps: true));

		using (Assert.Multiple())
		{
			await Assert.That(translated.Code).Contains("u_xlat16_0 = hlsl_normalMapForMobile(_BumpMap.Sample(sampler_BumpMap, i.texcoord));");
			await Assert.That(translated.Code).Contains("float4 hlsl_normalMapForMobile(float4 packed)");
			await Assert.That(translated.Code).DoesNotContain("glsl_normalMapAsRgb");
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(GlesTestPrograms.ToSource(translated), "frag", "ps_4_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task Hlsl2GlslAttributeNamesGetTheirSemantics()
	{
		// GLES 2.0 programs from hlsl2glsl name the vertex inputs after the fixed-function attributes.
		string vertex = """
			#version 100
			attribute vec4 _glesVertex;
			attribute vec4 _glesColor;
			attribute vec3 _glesNormal;
			attribute vec4 _glesTANGENT;
			attribute vec4 _glesMultiTexCoord0;
			attribute vec4 _glesMultiTexCoord1;
			varying highp vec4 xlv_TEXCOORD0;
			void main()
			{
			    gl_Position = _glesVertex;
			    xlv_TEXCOORD0 = _glesColor + _glesTANGENT + _glesMultiTexCoord0 + _glesMultiTexCoord1 + vec4(_glesNormal, 0.0);
			}
			""";
		string fragment = """
			#version 100
			varying highp vec4 xlv_TEXCOORD0;
			void main()
			{
			    gl_FragData[0] = xlv_TEXCOORD0;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct appdata\n{\n\tfloat4 vertex : POSITION;\n\tfloat4 color : COLOR0;\n\tfloat3 normal : NORMAL;\n\tfloat4 tangent : TANGENT;\n\tfloat4 texcoord : TEXCOORD0;\n\tfloat4 texcoord1 : TEXCOORD1;\n};");
			await Assert.That(program.VertexIssues).IsEmpty();
		}
	}

	[Test]
	public async Task VertexInputsWithoutARecognizableSemanticAreReported()
	{
		string vertex = """
			#version 300 es
			in highp vec4 in_POSITION0;
			in highp vec4 customData;
			out highp vec4 vs_TEXCOORD0;
			void main()
			{
			    gl_Position = in_POSITION0;
			    vs_TEXCOORD0 = customData;
			    return;
			}
			""";
		string fragment = """
			#version 300 es
			precision highp float;
			in highp vec4 vs_TEXCOORD0;
			layout(location = 0) out mediump vec4 SV_Target0;
			void main()
			{
			    SV_Target0 = vs_TEXCOORD0;
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("struct appdata\n{\n\tfloat4 vertex : POSITION;\n\tfloat4 texcoord : TEXCOORD0;\n};");
			await Assert.That(program.VertexIssues).IsEquivalentTo(["The vertex input customData has no recognizable semantic; it was given TEXCOORD0."]);
		}
	}

	[Test]
	public async Task VertexTextureReadsSampleMipZero()
	{
		string vertex = """
			#version 300 es
			uniform highp sampler2D _HeightMap;
			in highp vec4 in_POSITION0;
			void main()
			{
			    gl_Position = in_POSITION0 + texture(_HeightMap, in_POSITION0.xy);
			    return;
			}
			""";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		await Assert.That(program.Code).Contains("o.position = v.vertex + _HeightMap.SampleLevel(sampler_HeightMap, v.vertex.xy, 0);");
	}

	[Test]
	public async Task ImmediateConstantArraysBecomeStaticConstArrays()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 ImmCB_0[2]; int u_xlati0;", """
			ImmCB_0[0] = vec4(1.0,0.0,0.0,0.0);
			ImmCB_0[1] = vec4(0.0,1.0,0.0,0.0);
			u_xlati0 = int(vs_TEXCOORD0.x);
			SV_Target0 = ImmCB_0[u_xlati0];
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("static const float4 ImmCB_0[2] = { float4(1.0, 0.0, 0.0, 0.0), float4(0.0, 1.0, 0.0, 0.0) };");
			await Assert.That(program.Code).DoesNotContain("ImmCB_0[0] =");
		}
	}

	[Test]
	public async Task ArrayWrittenAfterItsInitializationStaysAnArray()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 ImmCB_0[2];", """
			ImmCB_0[0] = vec4(1.0);
			ImmCB_0[1] = vec4(0.0);
			ImmCB_0[1].x = vs_TEXCOORD0.x;
			SV_Target0 = ImmCB_0[1];
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("float4 ImmCB_0[2];");
			await Assert.That(program.Code).Contains("ImmCB_0[0] = (float4)1.0;");
		}
	}

	[Test]
	public async Task HelperFunctionsThatDifferBetweenStagesAreRenamed()
	{
		string vertex = """
			#version 300 es
			in highp vec4 in_POSITION0;
			vec4 adjust(vec4 value) { return value * 2.0; }
			void main()
			{
			    gl_Position = adjust(in_POSITION0);
			    return;
			}
			""";
		string fragment = """
			#version 300 es
			precision highp float;
			layout(location = 0) out mediump vec4 SV_Target0;
			vec4 adjust(vec4 value) { return value * 0.5; }
			void main()
			{
			    SV_Target0 = adjust(vec4(1.0));
			    return;
			}
			""";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("float4 adjust(float4 value)");
			await Assert.That(program.Code).Contains("float4 adjust_frag(float4 value)");
			await Assert.That(program.Code).Contains("o.target = adjust_frag((float4)1.0);");
		}
	}

	[Test]
	public async Task StorageBufferArraysBecomeStructuredBuffers()
	{
		// HLSLcc writes Unity's particle instancing StructuredBuffer as a storage buffer of 32-bit words.
		string vertex = """
			#version 310 es
			uniform int unity_BaseInstanceID;
			struct unity_ParticleInstanceData_type {
				uint[14] value;
			};
			layout(std430, binding = 0) readonly buffer unity_ParticleInstanceData {
				unity_ParticleInstanceData_type unity_ParticleInstanceData_buf[];
			};
			in highp vec4 in_POSITION0;
			int u_xlati0;
			void main()
			{
			    u_xlati0 = gl_InstanceID + unity_BaseInstanceID;
			    gl_Position = in_POSITION0 + uintBitsToFloat(unity_ParticleInstanceData_buf[u_xlati0].value[(24 >> 2) + 1]);
			    return;
			}
			""";
		string fragment = "#version 310 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("struct unity_ParticleInstanceData_type\n{\n\tuint value[14];\n};");
			await Assert.That(source).Contains("StructuredBuffer<unity_ParticleInstanceData_type> unity_ParticleInstanceData;");
			await Assert.That(program.Code).Contains("o.position = v.vertex + asfloat(unity_ParticleInstanceData[u_xlati0].value[(24 >> 2) + 1]);");
			await Assert.That(program.NeedsShaderModel5).IsTrue();
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(source, "vert", "vs_5_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task ExternalTexturesAreRejectedWithAReason()
	{
		string program = GlesTestPrograms.Program("#version 100\n#extension GL_OES_EGL_image_external : require\nvoid main() { }", "#version 100\nvoid main() { }");

		await Assert.That(() => GlesProgramTranslator.Translate(program)).Throws<GlslTranslationException>().WithMessageContaining("GL_OES_EGL_image_external", StringComparison.Ordinal);
	}

	[Test]
	public async Task MultiviewUsesUnitysMultiviewDeclaration()
	{
		// UNITY_DECLARE_MULTIVIEW(2) declares this constant buffer, which HLSLcc turns into gl_ViewID_OVR and num_views.
		string vertex = """
			#version 300 es
			#extension GL_OVR_multiview2 : require
			layout(num_views = 2) in;
			in highp vec4 in_POSITION0;
			flat out highp uint vs_BLENDINDICES0;
			void main()
			{
			    gl_Position = in_POSITION0;
			    vs_BLENDINDICES0 = gl_ViewID_OVR;
			    return;
			}
			""";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("o.blendindices = gl_ViewID;");
			await Assert.That(program.Declarations.Single(d => d.Name == "OVR_multiview").Text).IsEqualTo("cbuffer OVR_multiview\n{\n\tuint gl_ViewID;\n\tuint numViews_2;\n};");
			await Assert.That(program.VertexIssues).IsEmpty();
		}
	}

	[Test]
	public async Task TranslatedProgramCompilesForDirect3D11()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(std140) uniform UnityPerMaterial { vec4 _MainTex_ST; mediump vec4 _Color; int _Mode; };
			uniform mediump sampler2D _MainTex;
			uniform highp sampler2DShadow hlslcc_zcmp_ShadowMap;
			vec4 u_xlat0;
			uint u_xlatu1;
			""", """
			u_xlat0 = texture(_MainTex, vs_TEXCOORD0 * _MainTex_ST.xy + _MainTex_ST.zw);
			u_xlatu1 = uint(_Mode) & 3u;
			switch (int(u_xlatu1)) {
			case 0:
			    u_xlat0 *= _Color;
			    break;
			default:
			    u_xlat0.x = texture(hlslcc_zcmp_ShadowMap, vec3(vs_TEXCOORD0, 0.5));
			    break;
			}
			for (int u_xlati_loop_1 = 0; u_xlati_loop_1 < _Mode; u_xlati_loop_1++)
			{
			    u_xlat0 = fract(u_xlat0 * 1.5);
			}
			if (u_xlat0.w < 0.5) { discard; }
			SV_Target0 = u_xlat0;
			""");
		string source = GlesTestPrograms.ToSource(program);

		D3DCompileResult vertex = D3DShaderCompiler.Compile(source, "vert", "vs_4_0", []);
		D3DCompileResult fragment = D3DShaderCompiler.Compile(source, "frag", "ps_4_0", []);

		using (Assert.Multiple())
		{
			await Assert.That(vertex.Success).IsTrue().Because(vertex.Messages);
			await Assert.That(fragment.Success).IsTrue().Because(fragment.Messages);
		}
	}

	[Test]
	public async Task TranslationCompilesToTheSameInstructionsAsTheEquivalentHlsl()
	{
		// HLSLcc's GLSL for "_MainTex.Sample(...) * _Color" with the matrix transform written as column multiply-adds.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string vertex = """
			#version 300 es
			uniform vec4 hlslcc_mtx4x4unity_ObjectToWorld[4];
			uniform vec4 _MainTex_ST;
			in highp vec4 in_POSITION0;
			in highp vec2 in_TEXCOORD0;
			out highp vec2 vs_TEXCOORD0;
			vec4 u_xlat0;
			void main()
			{
			    u_xlat0 = in_POSITION0.yyyy * hlslcc_mtx4x4unity_ObjectToWorld[1];
			    u_xlat0 = hlslcc_mtx4x4unity_ObjectToWorld[0] * in_POSITION0.xxxx + u_xlat0;
			    u_xlat0 = hlslcc_mtx4x4unity_ObjectToWorld[2] * in_POSITION0.zzzz + u_xlat0;
			    gl_Position = hlslcc_mtx4x4unity_ObjectToWorld[3] * in_POSITION0.wwww + u_xlat0;
			    vs_TEXCOORD0.xy = in_TEXCOORD0.xy * _MainTex_ST.xy + _MainTex_ST.zw;
			    return;
			}
			""";
		string fragment = GlesTestPrograms.FragmentHeader + """

			uniform mediump vec4 _Color;
			UNITY_LOCATION(0) uniform mediump sampler2D _MainTex;
			void main()
			{
			    SV_Target0 = texture(_MainTex, vs_TEXCOORD0.xy) * _Color;
			    return;
			}
			""";
		string reference = """
			float4x4 unity_ObjectToWorld;
			float4 _MainTex_ST;
			float4 _Color;
			Texture2D _MainTex;
			SamplerState sampler_MainTex;
			struct v2f { float4 position : SV_POSITION; float2 texcoord : TEXCOORD0; };
			v2f vert(float4 vertex : POSITION, float2 texcoord : TEXCOORD0)
			{
				v2f o;
				o.position = mul(unity_ObjectToWorld, vertex);
				o.texcoord = texcoord * _MainTex_ST.xy + _MainTex_ST.zw;
				return o;
			}
			float4 frag(v2f i) : SV_Target0 { return _MainTex.Sample(sampler_MainTex, i.texcoord) * _Color; }
			""";
		string program = GlesTestPrograms.Program(vertex, "#define UNITY_LOCATION(x) layout(location = x)\n" + fragment);
		string source = GlesTestPrograms.ToSource(GlesProgramTranslator.Translate(program));

		(string Entry, string Profile)[] stages = [("vert", "vs_4_0"), ("frag", "ps_4_0")];
		using (Assert.Multiple())
		{
			foreach ((string entry, string profile) in stages)
			{
				ProgramMatch match = ProgramComparer.Compare(ShaderRoundTrip.Compile(reference, entry, profile), ShaderRoundTrip.Compile(source, entry, profile), new());
				await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{entry}: {string.Join(", ", match.OpcodeDifferences)}");
				await Assert.That(match.InputSignatureMatches && match.OutputSignatureMatches).IsTrue().Because($"{entry}: {string.Join("; ", match.Mismatches)}");
			}
		}
	}
}
