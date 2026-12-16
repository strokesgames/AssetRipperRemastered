using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for the clip space constants Unity compiles into GLSL vertex stages, which other APIs need in their own conventions.
/// </summary>
internal class GlesClipSpaceTests
{
	/// <summary>
	/// HLSLcc's GLSL for the vertex stage of Unity's blit: a fullscreen triangle from the vertex index at UNITY_NEAR_CLIP_VALUE.
	/// </summary>
	public const string BlitVertex = """
		#version 300 es
		uniform 	vec4 _BlitScaleBias;
		out highp vec2 vs_TEXCOORD0;
		vec2 u_xlat0;
		uvec3 u_xlatu0;
		int int_bitfieldInsert(int base, int insert, int offset, int bits) {
		    uint mask = uint(~(int(~0) << uint(bits)) << uint(offset));
		    return int((uint(base) & ~mask) | ((uint(insert) << uint(offset)) & mask));
		}
		void main()
		{
		    u_xlatu0.x =  uint(int(int_bitfieldInsert(0, gl_VertexID, 1 & int(0x1F), 1)));
		    u_xlatu0.z = uint(uint(gl_VertexID) & 2u);
		    u_xlat0.xy = vec2(u_xlatu0.xz);
		    gl_Position.xy = u_xlat0.xy * vec2(2.0, 2.0) + vec2(-1.0, -1.0);
		    vs_TEXCOORD0.xy = u_xlat0.xy * _BlitScaleBias.xy + _BlitScaleBias.zw;
		    gl_Position.zw = vec2(-1.0, 1.0);
		    return;
		}
		""";

	public const string BlitFragment = """
		#version 300 es
		precision highp float;
		precision highp int;
		uniform mediump sampler2D _BlitTexture;
		in highp vec2 vs_TEXCOORD0;
		layout(location = 0) out mediump vec4 SV_Target0;
		void main()
		{
		    SV_Target0 = texture(_BlitTexture, vs_TEXCOORD0.xy);
		    return;
		}
		""";

	[Test]
	public async Task FullscreenTrianglesGetTheClipSpaceOfTheTargetApi()
	{
		string text = GlesTestPrograms.Program(BlitVertex, BlitFragment);
		GlesTranslatedProgram program = GlesProgramTranslator.Translate(text, text, new GlesTranslationOptions([], [], CullsNothing: true));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("v2f glsl_toApiClipSpace(v2f o)\n{\n#if !(defined(SHADER_API_GLES) || defined(SHADER_API_GLES3) || defined(SHADER_API_GLCORE) || defined(SHADER_API_OPENGL))");
			await Assert.That(program.Code).Contains("\to.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).Contains("\to.positionCS.y = -o.positionCS.y;");
			await Assert.That(program.Code).Contains("\to.positionCS.zw = float2(-1.0, 1.0);\n\treturn glsl_toApiClipSpace(o);\n}");
			await Assert.That(program.VertexIssues).IsEmpty();
		}

		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		string source = GlesTestPrograms.ToSource(program);
		D3DCompileResult direct3D = D3DShaderCompiler.Compile(source, "vert", "vs_4_0", []);
		D3DCompileResult openGL = D3DShaderCompiler.Compile(source, "vert", "vs_4_0", ["SHADER_API_GLES3"]);
		using (Assert.Multiple())
		{
			await Assert.That(direct3D.Success).IsTrue().Because(direct3D.Messages);
			await Assert.That(openGL.Success).IsTrue().Because(openGL.Messages);
			// Compiled for OpenGL, the program keeps its own constants.
			await Assert.That(direct3D.Bytecode.SequenceEqual(openGL.Bytecode)).IsFalse();
		}
	}

	[Test]
	public async Task FullscreenTrianglesOfPassesThatCullAreNotFlipped()
	{
		// Flipping reverses the winding, which a pass with Cull Back would then cull.
		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(BlitVertex, BlitFragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("	o.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).DoesNotContain("o.positionCS.y = -o.positionCS.y;");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task ConstantDepthOfOtherProgramsIsMappedWithoutAFlip()
	{
		// A vertex stage with inputs that draws at the far plane, UNITY_RAW_FAR_CLIP_VALUE.
		string vertex = """
			#version 300 es
			in highp vec4 in_POSITION0;
			void main()
			{
			    gl_Position.xy = in_POSITION0.xy;
			    gl_Position.zw = vec2(1.0, 1.0);
			    return;
			}
			""";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";
		string text = GlesTestPrograms.Program(vertex, fragment);

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(text, text, new GlesTranslationOptions([], [], CullsNothing: true));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\to.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).DoesNotContain("o.positionCS.y = -o.positionCS.y;");
			await Assert.That(program.Code).Contains("return glsl_toApiClipSpace(o);");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task QuadsThatUniformsPlaceAreNotFlipped()
	{
		// HLSLcc's GLSL for a lens flare: a quad from the vertex index, scaled, rotated and moved by uniforms to the flare's screen
		// position, at depth 1 for every API. The uniforms mean the same on every API, so a flip would mirror the flare.
		string vertex = """
			#version 300 es
			uniform 	vec4 _ScaledScreenParams;
			uniform 	vec4 _FlareData0;
			uniform 	vec4 _FlareData2;
			out highp vec2 vs_TEXCOORD0;
			vec2 u_xlat0;
			int u_xlati0;
			uvec2 u_xlatu0;
			vec2 u_xlat1;
			float u_xlat4;
			void main()
			{
			    u_xlati0 = int(uint(uint(gl_VertexID) & 1u));
			    u_xlatu0.y = uint(uint(gl_VertexID) >> (1u & uint(0x1F)));
			    u_xlati0 = (-u_xlati0) + (-int(u_xlatu0.y)) + 1;
			    u_xlatu0.x = uint(uint(u_xlati0) & 1u);
			    u_xlat1.xy = vec2(u_xlatu0.yx);
			    vs_TEXCOORD0.xy = u_xlat1.xy;
			    u_xlat0.xy = u_xlat1.xy * vec2(2.0, 2.0) + vec2(-1.0, -1.0);
			    u_xlat0.xy = u_xlat0.xy * _FlareData2.zw;
			    u_xlat4 = u_xlat0.y * _FlareData0.y;
			    u_xlat1.x = u_xlat0.x * _FlareData0.x + (-u_xlat4);
			    u_xlat1.y = dot(u_xlat0.yx, _FlareData0.xy);
			    u_xlat1.x = u_xlat1.x * (_ScaledScreenParams.y / _ScaledScreenParams.x);
			    gl_Position.xy = u_xlat1.xy + _FlareData2.xy + _FlareData0.zw;
			    gl_Position.zw = vec2(1.0, 1.0);
			    return;
			}
			""";
		string fragment = """
			#version 300 es
			precision highp float;
			uniform mediump sampler2D _FlareTex;
			in highp vec2 vs_TEXCOORD0;
			layout(location = 0) out mediump vec4 SV_Target0;
			void main()
			{
			    SV_Target0 = texture(_FlareTex, vs_TEXCOORD0.xy);
			    return;
			}
			""";
		string text = GlesTestPrograms.Program(vertex, fragment);

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(text, text, new GlesTranslationOptions([], [], CullsNothing: true));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\to.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).DoesNotContain("o.positionCS.y = -o.positionCS.y;");
			await Assert.That(program.Code).Contains("return glsl_toApiClipSpace(o);");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	public async Task SpirvCrossFullscreenTrianglesAreConvertedAndFlipped()
	{
		// SPIRV-Cross's GLSL for the blit vertex of a shader compiled with DXC: the position is one vec4 constructor.
		string vertex = """
			#version 300 es
			out highp vec2 out_var_TEXCOORD0;
			void main()
			{
			    uint _22 = uint(gl_VertexID);
			    vec2 _27 = vec2(float((_22 << 1u) & 2u), float(_22 & 2u));
			    gl_Position = vec4((_27 * 2.0) - vec2(1.0), -1.0, 1.0);
			    out_var_TEXCOORD0 = _27;
			}
			""";
		string fragment = """
			#version 300 es
			precision highp float;
			precision highp int;
			uniform highp sampler2D _BlitTexture;
			in highp vec2 in_var_TEXCOORD0;
			layout(location = 0) out highp vec4 out_var_SV_Target;
			void main()
			{
			    out_var_SV_Target = texture(_BlitTexture, in_var_TEXCOORD0);
			}
			""";
		string text = GlesTestPrograms.Program(vertex, fragment);

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(text, text, new GlesTranslationOptions([], [], CullsNothing: true));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\to.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).Contains("\to.positionCS.y = -o.positionCS.y;");
			await Assert.That(program.Code).Contains("return glsl_toApiClipSpace(o);");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	[Arguments("gl_Position.xyw = in_POSITION0.xyw;\n    gl_Position.z = -1.0;")]
	[Arguments("gl_Position.xyw = in_POSITION0.xyw;\n    gl_Position.z = 1.0;")]
	[Arguments("gl_Position = vec4(in_POSITION0.xy, -1.0, 1.0);")]
	[Arguments("gl_Position = vec4(in_POSITION0.x * 2.0, in_POSITION0.y, vec2(-1.0, 1.0));")]
	[Arguments("gl_Position.xy = in_POSITION0.xy;\n    gl_Position.zw = vec2(1.0);")]
	public async Task ConstantDepthsOfEveryFormAreConverted(string body)
	{
		string vertex = $"#version 300 es\nin highp vec4 in_POSITION0;\nvoid main()\n{{\n    {body}\n    return;\n}}\n";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("\to.positionCS.z = (o.positionCS.w - o.positionCS.z) * 0.5;");
			await Assert.That(program.Code).Contains("return glsl_toApiClipSpace(o);");
			await GlesTestCompiler.AssertCompiles(program);
		}
	}

	[Test]
	[Arguments("gl_Position = in_POSITION0;")]
	[Arguments("gl_Position = in_POSITION0;\n    gl_Position.z = -1.0;")]
	[Arguments("gl_Position.xyw = in_POSITION0.xyw;\n    gl_Position.z = in_POSITION0.z * 2.0;")]
	// Depth 0, which shaders written for every API use (the post-processing stack's fullscreen vertex), is inside every API's range.
	[Arguments("gl_Position.xy = in_POSITION0.xy;\n    gl_Position.zw = vec2(0.0, 1.0);")]
	public async Task PositionsThatDoNotHaveAConstantDepthAreUnchanged(string body)
	{
		string vertex = $"#version 300 es\nin highp vec4 in_POSITION0;\nvoid main()\n{{\n    {body}\n    return;\n}}\n";
		string fragment = "#version 300 es\nprecision highp float;\nlayout(location = 0) out mediump vec4 SV_Target0;\nvoid main()\n{\n    SV_Target0 = vec4(1.0);\n    return;\n}\n";

		GlesTranslatedProgram program = GlesProgramTranslator.Translate(GlesTestPrograms.Program(vertex, fragment));

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).DoesNotContain(GlesClipSpace.HelperName);
			await Assert.That(program.Code).Contains("\treturn o;\n}");
		}
	}
}
