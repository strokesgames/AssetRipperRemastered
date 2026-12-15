using AssetRipper.ShaderDecompiler.Gles;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Gles;

/// <summary>
/// Tests for translating GLSL expressions and built-in functions to HLSL, on fragment stages in the style of Unity's HLSLcc output.
/// </summary>
internal class GlslExpressionTranslationTests
{
	[Test]
	public async Task SingleArgumentVectorConstructorsBecomeCasts()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec3 u_xlat0; float u_xlat6; uvec2 u_xlatu0;", """
			u_xlat0.xyz = vec3(u_xlat6) * u_xlat0.xyz;
			u_xlatu0.xy = uvec2(u_xlat0.xy);
			SV_Target0 = vec4(u_xlat0.xyzz);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0.xyz = (float3)u_xlat6 * u_xlat0.xyz;");
			await Assert.That(program.Code).Contains("u_xlatu0.xy = (uint2)u_xlat0.xy;");
			await Assert.That(program.Code).Contains("o.target = u_xlat0.xyzz;");
		}
	}

	[Test]
	public async Task MatrixProductsBecomeMulWithSwappedOperands()
	{
		// Matrices are stored transposed, so the GLSL product v * M is mul(M, v) in HLSL.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(std140) uniform UnityPerDraw { layout(row_major) mat4 unity_ObjectToWorld; };
			vec4 u_xlat0;
			""", """
			u_xlat0 = vec4(vs_TEXCOORD0, 0.0, 1.0) * unity_ObjectToWorld;
			u_xlat0 = unity_ObjectToWorld * u_xlat0;
			SV_Target0 = u_xlat0;
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0 = mul(unity_ObjectToWorld, float4(i.texcoord, 0.0, 1.0));");
			await Assert.That(program.Code).Contains("u_xlat0 = mul(u_xlat0, unity_ObjectToWorld);");
			await Assert.That(GlesTestPrograms.ToSource(program)).Contains("float4x4 unity_ObjectToWorld;");
		}
	}

	[Test]
	public async Task VectorEqualityComparesWholeVectors()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec2 u_xlat0; bool u_xlatb0; bvec2 u_xlatb1;", """
			u_xlatb0 = u_xlat0 == vs_TEXCOORD0;
			u_xlatb1 = lessThan(u_xlat0, vs_TEXCOORD0);
			u_xlatb1 = equal(u_xlat0, vs_TEXCOORD0);
			SV_Target0 = vec4(u_xlatb0 ? 1.0 : 0.0);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlatb0 = all(u_xlat0 == i.texcoord);");
			await Assert.That(program.Code).Contains("u_xlatb1 = u_xlat0 < i.texcoord;");
			await Assert.That(program.Code).Contains("u_xlatb1 = u_xlat0 == i.texcoord;");
		}
	}

	[Test]
	public async Task BuiltInFunctionsAreRenamed()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 u_xlat0; bvec4 u_xlatb1;", """
			u_xlat0.x = inversesqrt(u_xlat0.x);
			u_xlat0.y = fract(u_xlat0.y);
			u_xlat0.z = dFdx(u_xlat0.z) + dFdy(u_xlat0.w);
			u_xlat0.w = atan(u_xlat0.x, u_xlat0.y);
			u_xlat0.x = roundEven(u_xlat0.x);
			u_xlat0 = mix(u_xlat0, vec4(1.0), 0.5);
			u_xlat0 = mix(u_xlat0, vec4(1.0), u_xlatb1);
			u_xlat0.x = intBitsToFloat(floatBitsToInt(u_xlat0.x));
			SV_Target0 = u_xlat0;
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0.x = rsqrt(u_xlat0.x);");
			await Assert.That(program.Code).Contains("u_xlat0.y = frac(u_xlat0.y);");
			await Assert.That(program.Code).Contains("u_xlat0.z = ddx(u_xlat0.z) + ddy(u_xlat0.w);");
			await Assert.That(program.Code).Contains("u_xlat0.w = atan2(u_xlat0.x, u_xlat0.y);");
			await Assert.That(program.Code).Contains("u_xlat0.x = round(u_xlat0.x);");
			await Assert.That(program.Code).Contains("u_xlat0 = lerp(u_xlat0, (float4)1.0, 0.5);");
			await Assert.That(program.Code).Contains("u_xlat0 = u_xlatb1 ? (float4)1.0 : u_xlat0;");
			await Assert.That(program.Code).Contains("u_xlat0.x = asfloat(asint(u_xlat0.x));");
		}
	}

	[Test]
	[Arguments("dFdxFine", "ddx_fine")]
	[Arguments("dFdyFine", "ddy_fine")]
	[Arguments("dFdxCoarse", "ddx_coarse")]
	[Arguments("dFdyCoarse", "ddy_coarse")]
	public async Task FineAndCoarseDerivativesNeedShaderModel5(string glsl, string hlsl)
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 u_xlat0;", $$"""
			u_xlat0.x = {{glsl}}(vs_TEXCOORD0.x);
			SV_Target0 = u_xlat0;
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains($"u_xlat0.x = {hlsl}(i.texcoord.x);");
			await Assert.That(program.NeedsShaderModel5).IsTrue();
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(GlesTestPrograms.ToSource(program), "frag", "ps_5_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task FineAndCoarseWidthsNeedNoShaderModel5()
	{
		// HLSL has no fine or coarse fwidth, so both become fwidth, which Shader Model 4 has.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 u_xlat0;", """
			u_xlat0.x = fwidthFine(vs_TEXCOORD0.x) + fwidthCoarse(vs_TEXCOORD0.y);
			SV_Target0 = u_xlat0;
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0.x = fwidth(i.texcoord.x) + fwidth(i.texcoord.y);");
			await Assert.That(program.NeedsShaderModel5).IsFalse();
		}
	}

	[Test]
	public async Task ModUsesAFlooringHelper()
	{
		// HLSL fmod truncates toward zero; GLSL mod floors, which differs for negative values.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec3 u_xlat0;", """
			u_xlat0 = mod(u_xlat0, 2.0);
			SV_Target0 = vec4(u_xlat0, 1.0);
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlat0 = glsl_mod(u_xlat0, (float3)2.0);");
			await Assert.That(program.Code).Contains("float3 glsl_mod(float3 x, float3 y)");
			await Assert.That(program.Code).Contains("return x - y * floor(x / y);");
		}
	}

	[Test]
	public async Task IntegerHelpersAndBitfieldBuiltinsTranslate()
	{
		// HLSLcc defines op_not for ES 3.0; ES 3.1 code calls the bitfield built-ins, which HLSL lacks.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			int op_not(int value) { return -value - 1; }
			ivec2 op_not(ivec2 a) { a.x = op_not(a.x); a.y = op_not(a.y); return a; }
			int u_xlati0;
			ivec2 u_xlati1;
			uint u_xlatu2;
			""", """
			u_xlati0 = int(vs_TEXCOORD0.x);
			u_xlati1 = ivec2(vs_TEXCOORD0);
			u_xlatu2 = uint(vs_TEXCOORD0.y);
			u_xlati0 = op_not(u_xlati0);
			u_xlati1 = op_not(u_xlati1);
			u_xlati0 = bitfieldInsert(0, u_xlati0, 1 & int(0x1F), 3);
			u_xlatu2 = bitfieldExtract(u_xlatu2, 13, 8);
			u_xlatu2 = uint(bitCount(u_xlatu2)) + uint(findMSB(u_xlati0));
			SV_Target0 = vec4(float(u_xlati0), float(u_xlatu2), vec2(u_xlati1));
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("int op_not(int value)");
			await Assert.That(program.Code).Contains("int2 op_not(int2 a)");
			await Assert.That(program.Code).Contains("u_xlati1 = op_not(u_xlati1);");
			await Assert.That(program.Code).Contains("u_xlati0 = glsl_bitfieldInsert(0, u_xlati0, 1 & 0x1F, 3);");
			await Assert.That(program.Code).Contains("int glsl_bitfieldInsert(int base, int insert, int offset, int bits)");
			await Assert.That(program.Code).Contains("uint glsl_bitfieldExtract(uint value, int offset, int bits)");
			await Assert.That(program.Code).Contains("u_xlatu2 = uint(countbits(u_xlatu2)) + uint(firstbithigh(u_xlati0));");
			await Assert.That(program.NeedsShaderModel5).IsTrue();
			if (D3DShaderCompiler.IsAvailable)
			{
				D3DCompileResult compiled = D3DShaderCompiler.Compile(GlesTestPrograms.ToSource(program), "frag", "ps_5_0", []);
				await Assert.That(compiled.Success).IsTrue().Because(compiled.Messages);
			}
		}
	}

	[Test]
	public async Task TexcoordSwizzlesBecomeXyzw()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("vec4 u_xlat0;", """
			u_xlat0 = u_xlat0.stpq + u_xlat0.rgba;
			SV_Target0 = u_xlat0;
			""");

		await Assert.That(program.Code).Contains("u_xlat0 = u_xlat0.xyzw + u_xlat0.rgba;");
	}

	[Test]
	public async Task MixedBitwiseOperatorsArePrecedenceCorrectAndParenthesized()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("uint u_xlatu0; uint u_xlatu1;", """
			u_xlatu0 = (u_xlatu0 & 255u) | ((u_xlatu1 << 8u) & 65280u);
			u_xlatu1 = u_xlatu0 >> (16u & uint(0x1F));
			SV_Target0 = vec4(float(u_xlatu0));
			""");

		using (Assert.Multiple())
		{
			await Assert.That(program.Code).Contains("u_xlatu0 = (u_xlatu0 & 255u) | ((u_xlatu1 << 8u) & 65280u);");
			await Assert.That(program.Code).Contains("u_xlatu1 = u_xlatu0 >> (16u & uint(0x1F));");
		}
	}

	[Test]
	public async Task HlslccColumnArraysBecomeMatrixColumns()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			uniform vec4 hlslcc_mtx4x4unity_MatrixV[4];
			uniform vec4 hlslcc_mtx4x4_MainLightWorldToShadow[20];
			vec4 u_xlat0;
			int u_xlati1;
			""", """
			u_xlat0 = hlslcc_mtx4x4unity_MatrixV[1] * vs_TEXCOORD0.xxxx;
			u_xlat0 = hlslcc_mtx4x4_MainLightWorldToShadow[(u_xlati1 + 1)] + hlslcc_mtx4x4_MainLightWorldToShadow[6];
			SV_Target0 = u_xlat0;
			""");
		string source = GlesTestPrograms.ToSource(program);

		using (Assert.Multiple())
		{
			await Assert.That(source).Contains("float4x4 unity_MatrixV;");
			await Assert.That(source).Contains("float4x4 _MainLightWorldToShadow[5];");
			await Assert.That(program.Code).Contains("u_xlat0 = unity_MatrixV._m01_m11_m21_m31 * i.texcoord.xxxx;");
			await Assert.That(program.Code).Contains("transpose(_MainLightWorldToShadow[uint(u_xlati1 + 1) / 4u])[uint(u_xlati1 + 1) % 4u]");
			await Assert.That(program.Code).Contains("_MainLightWorldToShadow[1]._m02_m12_m22_m32");
		}
	}

	[Test]
	public async Task UnusedBlockMembersGetTheirNamesBack()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(std140) uniform UnityPerMaterial {
				vec4 Xhlslcc_UnusedX_MainTex_ST;
				mediump vec4 _Color;
				vec4 Xhlslcc_UnusedXhlslcc_mtx4x4_Matrix[4];
			};
			""", "SV_Target0 = _Color;");
		HlslDeclaration buffer = program.Declarations.Single(d => d.Kind == HlslDeclarationKind.ConstantBuffer);

		using (Assert.Multiple())
		{
			await Assert.That(buffer.Name).IsEqualTo("UnityPerMaterial");
			await Assert.That(buffer.Text).IsEqualTo("cbuffer UnityPerMaterial\n{\n\tfloat4 _MainTex_ST;\n\tfloat4 _Color;\n\tfloat4x4 _Matrix;\n};");
		}
	}

	[Test]
	public async Task GlobalsBlockBecomesLooseUniforms()
	{
		// Programs compiled through SPIR-V keep $Globals as a block named _Globals.
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("""
			layout(std140) uniform _Globals { vec4 Xhlslcc_UnusedX_Time; mediump vec4 _Tint; };
			""", "SV_Target0 = _Tint;");

		using (Assert.Multiple())
		{
			await Assert.That(program.Declarations.Any(d => d.Kind == HlslDeclarationKind.ConstantBuffer)).IsFalse();
			await Assert.That(program.Declarations.Single(d => d.Name == "_Tint").Text).IsEqualTo("float4 _Tint;");
			await Assert.That(program.Declarations.Any(d => d.Name == "_Time")).IsFalse();
		}
	}

	[Test]
	public async Task ColumnMajorUniformMatricesAreTransposedOnRead()
	{
		GlesTranslatedProgram program = GlesTestPrograms.TranslateFragment("uniform mat3 _Rotation; vec3 u_xlat0;", """
			u_xlat0 = _Rotation * vec3(vs_TEXCOORD0, 1.0);
			SV_Target0 = vec4(u_xlat0, 1.0);
			""");

		await Assert.That(program.Code).Contains("u_xlat0 = mul(float3(i.texcoord, 1.0), transpose(_Rotation));");
	}
}
