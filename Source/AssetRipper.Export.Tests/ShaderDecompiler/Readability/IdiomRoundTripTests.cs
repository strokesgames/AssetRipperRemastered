namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Compiles shaders that use the functions the compiler expands, decompiles them and checks that the calls come back
/// and compile to exactly the program the expanded form compiles to.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class IdiomRoundTripTests
{
	private const string Matrices = """
		cbuffer UnityPerDraw { float4x4 unity_ObjectToWorld; float4x4 unity_WorldToObject; };
		cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
		""";

	private const string PassThroughFragment = """
		float4 frag(v2f i) : SV_Target { return i.uv; }
		""";

	[Test]
	public async Task ObjectToClipPositionBecomesNestedMatrixMultiplications()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run(Matrices + """
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0)
			{
				v2f o;
				o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(p.xyz, 1.0)));
				o.uv = uv;
				return o;
			}
			""" + PassThroughFragment);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(v.positionOS.xyz, 1.0)))");
			await Assert.That(result.Hlsl).DoesNotContain("unity_ObjectToWorld._m");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task WorldPositionUsedTwiceStaysOneVariable()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run(Matrices + """
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION)
			{
				v2f o;
				float3 world = mul(unity_ObjectToWorld, float4(p.xyz, 1.0)).xyz;
				o.pos = mul(unity_MatrixVP, float4(world, 1.0));
				o.uv = float4(world, 1.0);
				return o;
			}
			""" + PassThroughFragment);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("mul(unity_ObjectToWorld, float4(v.positionOS.xyz, 1.0)).xyz;");
			await Assert.That(result.Hlsl).Contains("mul(unity_MatrixVP, float4(positionWS, 1.0))");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task NormalTransformBecomesVectorTimesMatrix()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run(Matrices + """
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float3 n : NORMAL)
			{
				v2f o;
				o.pos = p;
				o.uv = float4(normalize(mul(n, (float3x3)unity_WorldToObject)), 0.0);
				return o;
			}
			""" + PassThroughFragment);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("normalize(mul(v.normalOS, (float3x3)unity_WorldToObject))");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task DirectionTransformBecomesThreeByThreeMatrixTimesVector()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run(Matrices + """
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float3 d : NORMAL)
			{
				v2f o;
				o.pos = p;
				o.uv = float4(mul((float3x3)unity_ObjectToWorld, d), 1.0);
				return o;
			}
			""" + PassThroughFragment);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("mul((float3x3)unity_ObjectToWorld, v.normalOS)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task FullVectorTimesMatrixKeepsTheFourthColumn()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run(Matrices + """
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION)
			{
				v2f o;
				o.pos = mul(unity_MatrixVP, p);
				o.uv = p;
				return o;
			}
			""" + PassThroughFragment);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("mul(unity_MatrixVP, v.positionOS)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task LengthIsRebuilt()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float3 v : TEXCOORD0; };
			v2f vert(float4 p : POSITION) { v2f o; o.pos = p; o.v = p.xyz; return o; }
			float4 frag(v2f i) : SV_Target { return float4(length(i.v), 0.0, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("length(i.positionOS)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task DotProductSharedByLengthAndNormalizeStaysOneValue()
	{
		// The compiler computes dot(v, v) once for both; rebuilding both calls would compute it twice in the source.
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float3 v : TEXCOORD0; };
			v2f vert(float4 p : POSITION) { v2f o; o.pos = p; o.v = p.xyz; return o; }
			float4 frag(v2f i) : SV_Target { return float4(normalize(i.v) * length(i.v), 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("length(");
			await Assert.That(result.Hlsl).DoesNotContain("normalize(");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task NormalizeLerpAndReflectAreRebuilt()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			cbuffer UnityPerMaterial { float4 _ColorA; float4 _ColorB; float3 _Light; };
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float3 n : TEXCOORD1; float3 v : TEXCOORD2; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0, float3 n : NORMAL)
			{
				v2f o;
				o.pos = p;
				o.uv = uv;
				o.n = n;
				o.v = p.xyz;
				return o;
			}
			float4 frag(v2f i) : SV_Target
			{
				float3 n = normalize(i.n);
				float3 r = reflect(-normalize(i.v), n);
				float4 c = lerp(_ColorA, _ColorB, i.uv.x);
				return c + float4(r * dot(r, _Light), 0.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("reflect(-normalize(i.positionOS), normalize(i.normalOS))");
			await Assert.That(result.Hlsl).Contains("lerp(_ColorA, _ColorB, i.uv.xxxx)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task DistanceIsRebuilt()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			cbuffer UnityPerFrame { float3 _Center; };
			struct v2f { float4 pos : SV_POSITION; float3 a : TEXCOORD0; float3 b : TEXCOORD1; };
			v2f vert(float4 p : POSITION, float3 a : TEXCOORD0, float3 b : TEXCOORD1) { v2f o; o.pos = p; o.a = a; o.b = b; return o; }
			float4 frag(v2f i) : SV_Target
			{
				return float4(distance(i.a, i.b), length(_Center - i.a), length(i.b - i.a) * 2.0, 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("distance(i.uv, i.uv1)");
			await Assert.That(result.Hlsl).Contains("distance(_Center, i.uv)");
			await Assert.That(result.Hlsl).DoesNotContain("length(");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task PowerWithAComputedExponentIsRebuilt()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			cbuffer UnityPerMaterial { float _Exponent; };
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target
			{
				return float4(pow(i.uv.x, _Exponent), pow(i.uv.yz, 2.2), 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("pow(i.uv.x, _Exponent)");
			await Assert.That(result.Hlsl).Contains("pow(i.uv.yz, 2.2)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task PowerWithAnIntegerExponentStaysExpanded()
	{
		// The compiler writes pow(x, 2.0) as x * x and pow(x, 0.5) with a square root, so log2, mul and exp2 from
		// another source with these exponents must not become pow.
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target
			{
				return float4(exp2(log2(i.uv.x) * 2.0), exp2(log2(i.uv.y) * 0.5), exp2(log2(i.uv.z) * 3.0), 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("pow(");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task TextureSampleIsWrittenInsideTheExpressionThatUsesIt()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			cbuffer UnityPerMaterial { float4 _MainTex_ST; float4 _Color; };
			Texture2D _MainTex; SamplerState sampler_MainTex;
			struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float2 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv * _MainTex_ST.xy + _MainTex_ST.zw; return o; }
			float4 frag(v2f i) : SV_Target
			{
				return float4(_MainTex.Sample(sampler_MainTex, i.uv).xyz * _Color.xyz, 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("o.color.xyz = _MainTex.Sample(sampler_MainTex, i.uv).xyz * _Color.xyz;");
			await Assert.That(result.Hlsl).DoesNotContain("float4 tmp0;");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task ComparisonsInConditionsAreWrittenAsTests()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			cbuffer UnityPerMaterial { float _Cutoff; float4 _Color; };
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target
			{
				[branch] if (i.uv.x < _Cutoff)
				{
					discard;
				}
				return i.uv.y > 0.5 ? _Color : i.uv;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("if (i.uv.x < _Cutoff) {");
			await Assert.That(result.Hlsl).Contains("i.uv.y > 0.5 ? _Color : i.uv");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task StepIsWrittenAsASelectionOfTheConstant()
	{
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target { return i.uv * step(0.5, i.uv.x); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("? 1.0 : 0.0");
			await Assert.That(result.Hlsl).DoesNotContain("asuint(1.0)");
			await AssertSameProgram(result);
		}
	}

	[Test]
	public async Task ConstantsInSumsAreNotRegrouped()
	{
		// Shadow filter weights: 1 - x and the constant 2 stay in separate statements, so the compiler does not add 3.
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
			v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
			float4 frag(v2f i) : SV_Target
			{
				float2 a = 1.0 - i.uv.xy;
				float2 m = min(i.uv.zw, 0.0);
				return float4(a - m * m + 2.0, 0.0, 1.0);
			}
			""");

		await AssertSameProgram(result);
	}

	[Test]
	public async Task NestedSumsKeepTheirOrderOfEvaluation()
	{
		// c + (a + b) adds in another order than c + a + b, so the inner sum keeps its parentheses.
		ReadableFormsRoundTrip.Result result = ReadableFormsRoundTrip.Run("""
			struct v2f { float4 pos : SV_POSITION; float4 a : TEXCOORD0; float4 b : TEXCOORD1; float4 c : TEXCOORD2; };
			v2f vert(float4 p : POSITION, float4 a : TEXCOORD0, float4 b : TEXCOORD1, float4 c : TEXCOORD2) { v2f o; o.pos = p; o.a = a; o.b = b; o.c = c; return o; }
			float4 frag(v2f i) : SV_Target { return i.c * i.c + (i.a + i.b); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("(i.uv + i.uv1)");
			await AssertSameProgram(result);
		}
	}

	private static async Task AssertSameProgram(ReadableFormsRoundTrip.Result result)
	{
		using (Assert.Multiple())
		{
			await Assert.That(result.SameVertexProgram).IsTrue().Because($"the readable vertex function compiles to another program:\n{result.Hlsl}\n---\n{result.PlainHlsl}");
			await Assert.That(result.SameFragmentProgram).IsTrue().Because($"the readable fragment function compiles to another program:\n{result.Hlsl}\n---\n{result.PlainHlsl}");
			await Assert.That(result.SameVertexValues).IsTrue().Because($"the readable vertex function computes other values:\n{result.Hlsl}\n---\n{result.PlainHlsl}");
			await Assert.That(result.SameFragmentValues).IsTrue().Because($"the readable fragment function computes other values:\n{result.Hlsl}\n---\n{result.PlainHlsl}");
			await Assert.That(result.ComparedComponents).IsGreaterThan(0);
			await Assert.That(result.Vertex.InterfaceMatches).IsTrue();
			await Assert.That(result.Fragment.InterfaceMatches).IsTrue();
			await Assert.That(result.Vertex.RecompiledInstructionCount).IsEqualTo(result.Vertex.OriginalInstructionCount);
			await Assert.That(result.Fragment.RecompiledInstructionCount).IsEqualTo(result.Fragment.OriginalInstructionCount);
		}
	}
}
