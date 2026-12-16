namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Compiles pipelines with geometry shaders, decompiles every stage, compiles the output again and checks that each stage
/// matches its original program.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class GeometryShaderRoundTripTests
{
	private const string Declarations = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float _Extrude; int _Segments; };
		cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
		struct appdata { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct v2g { float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; };
		v2g vert(appdata v) { v2g o; o.positionWS = v.positionOS.xyz; o.normalWS = v.normalOS; o.uv = v.uv; return o; }
		""";

	[Test]
	public async Task TriangleStripWithPrimitiveIdKeepsEveryStage()
	{
		// Shader Model 4: emit and cut without streams, the primitive ID and an unrolled loop over the input vertices.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float edge : TEXCOORD1; nointerpolation uint primitive : TEXCOORD2; };
			[maxvertexcount(9)]
			void geom(triangle v2g input[3], uint primitiveId : SV_PrimitiveID, inout TriangleStream<g2f> stream)
			{
				float3 faceNormal = normalize(cross(input[1].positionWS - input[0].positionWS, input[2].positionWS - input[0].positionWS));
				float3 apex = (input[0].positionWS + input[1].positionWS + input[2].positionWS) / 3.0 + faceNormal * _Extrude;
				[unroll] for (int i = 0; i < 3; i++)
				{
					g2f o;
					o.primitive = primitiveId;
					o.normalWS = normalize(input[i].normalWS + faceNormal);
					o.positionCS = mul(unity_MatrixVP, float4(input[i].positionWS, 1.0));
					o.edge = 0.0;
					stream.Append(o);
					o.positionCS = mul(unity_MatrixVP, float4(input[(i + 1) % 3].positionWS, 1.0));
					stream.Append(o);
					o.positionCS = mul(unity_MatrixVP, float4(apex, 1.0));
					o.edge = 1.0;
					stream.Append(o);
					stream.RestartStrip();
				}
			}
			float4 frag(g2f i) : SV_Target { return _BaseColor * lerp(1.0, 0.6, i.edge) * ((i.primitive & 1u) != 0u ? 0.85 : 1.0) + i.normalWS.xyzz; }
			""", "4_0");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[maxvertexcount(9)]");
			await Assert.That(result.Hlsl).Contains("void geom(triangle v2g i[3], uint vPrim : SV_PrimitiveID, inout TriangleStream<g2f> stream)");
			await Assert.That(result.Hlsl).Contains("stream.Append(o);");
			await Assert.That(result.Hlsl).Contains("stream.RestartStrip();");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task InstancedGeometryShaderReadsTheVertexOfItsInstance()
	{
		// The vertex index comes from the instance ID, so the input is read with a relative index.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float fade : TEXCOORD0; nointerpolation uint instance : TEXCOORD1; };
			[instance(3)]
			[maxvertexcount(2)]
			void geom(triangle v2g input[3], uint instanceId : SV_GSInstanceID, inout LineStream<g2f> stream)
			{
				v2g source = input[instanceId];
				g2f o;
				o.instance = instanceId;
				o.fade = 1.0;
				o.positionCS = mul(unity_MatrixVP, float4(source.positionWS, 1.0));
				stream.Append(o);
				o.fade = 0.0;
				o.positionCS = mul(unity_MatrixVP, float4(source.positionWS + source.normalWS * _Extrude, 1.0));
				stream.Append(o);
			}
			float4 frag(g2f i) : SV_Target { return (i.instance == 0u ? _BaseColor : _BaseColor.bgra) * i.fade; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[instance(3)]");
			await Assert.That(result.Hlsl).Contains("uint vGSInstanceID : SV_GSInstanceID");
			await Assert.That(result.Hlsl).Contains("inout LineStream<g2f> stream");
			await Assert.That(result.Hlsl).Contains("#define geom_icp0(i, k) float4(i[(k)].texcoord0, 0.0)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task EmitThenCutAndAdjacentInputsAreKept()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			[maxvertexcount(6)]
			void geom(triangleadj v2g input[6], inout PointStream<g2f> stream)
			{
				[unroll] for (int i = 0; i < 6; i++)
				{
					g2f o;
					o.positionCS = mul(unity_MatrixVP, float4(input[i].positionWS, 1.0));
					o.uv = input[i].uv;
					stream.Append(o);
					stream.RestartStrip();
				}
			}
			float4 frag(g2f i) : SV_Target { return float4(i.uv, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("void geom(triangleadj v2g i[6], inout PointStream<g2f> stream)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task SeveralStreamsKeepTheirStreamIndex()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			struct capture { float3 normal : NORMAL; };
			[maxvertexcount(3)]
			void geom(point v2g input[1], inout PointStream<g2f> stream, inout PointStream<capture> captured)
			{
				g2f o;
				o.positionCS = mul(unity_MatrixVP, float4(input[0].positionWS, 1.0));
				o.uv = input[0].uv;
				stream.Append(o);
				capture c;
				c.normal = input[0].normalWS;
				captured.Append(c);
				captured.RestartStrip();
			}
			float4 frag(g2f i) : SV_Target { return float4(i.uv, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("inout PointStream<g2f_stream1> stream1");
			await Assert.That(result.Hlsl).Contains("stream1.Append(o1);");
			await Assert.That(result.Hlsl).Contains("stream1.RestartStrip();");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task PatchInputKeepsItsControlPointCount()
	{
		// A geometry shader can take a patch of control points instead of a primitive; the input has no primitive keyword then.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			[maxvertexcount(4)]
			void geom(InputPatch<v2g, 4> patch, inout TriangleStream<g2f> stream)
			{
				[unroll] for (int i = 0; i < 4; i++)
				{
					g2f o;
					o.positionCS = mul(unity_MatrixVP, float4(patch[i ^ (i >> 1)].positionWS + patch[i].normalWS * _Extrude, 1.0));
					o.uv = patch[i].uv;
					stream.Append(o);
				}
			}
			float4 frag(g2f i) : SV_Target { return float4(i.uv, 0.0, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["geom"].StageInfo?.InputPrimitive).IsEqualTo(string.Empty);
			await Assert.That(result.Programs["geom"].StageInfo?.InputVertexCount).IsEqualTo(4);
			await Assert.That(result.Hlsl).Contains("void geom(InputPatch<v2g, 4> i, inout TriangleStream<g2f> stream)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task FragmentWithoutOutputsAfterAGeometryShaderReturnsNothing()
	{
		// Shadow caster and depth-only passes of tessellated or extruded meshes have fragment programs without outputs.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			[maxvertexcount(3)]
			void geom(triangle v2g input[3], inout TriangleStream<g2f> stream)
			{
				[unroll] for (int i = 0; i < 3; i++)
				{
					g2f o;
					o.positionCS = mul(unity_MatrixVP, float4(input[i].positionWS + input[i].normalWS * _Extrude, 1.0));
					o.uv = input[i].uv;
					stream.Append(o);
				}
			}
			void frag(g2f i) { clip(i.uv.x - _BaseColor.a); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("void frag(g2f i)");
			await Assert.That(result.Hlsl).DoesNotContain("SV_Target");
			await Assert.That(result.Hlsl).DoesNotContain("struct fout");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task FloatPackedWithAnIntegerAfterAGeometryShaderIsNotInterpolated()
	{
		// The fragment reads nothing from register 2, so it declares no interpolation mode for it. The float there shares the
		// register with an integer, so it was declared nointerpolation; as a linear float it would be packed into register 1.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float3 a : TEXCOORD0; nointerpolation float b : TEXCOORD1; nointerpolation uint id : TEXCOORD2; };
			[maxvertexcount(3)]
			void geom(triangle v2g input[3], uint primitiveId : SV_PrimitiveID, inout TriangleStream<g2f> stream)
			{
				[unroll] for (int i = 0; i < 3; i++)
				{
					g2f o;
					o.positionCS = mul(unity_MatrixVP, float4(input[i].positionWS, 1.0));
					o.a = input[i].normalWS;
					o.b = input[i].uv.x;
					o.id = primitiveId;
					stream.Append(o);
				}
			}
			float4 frag(g2f i) : SV_Target { return float4(i.a, 1.0); }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("nointerpolation float texcoord1 : TEXCOORD1;");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task EarlyDepthStencilOfTheFragmentProgramIsKept()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunGeometry(Declarations + """
			struct g2f { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			RWStructuredBuffer<uint> _Counts : register(u1);
			[maxvertexcount(3)]
			void geom(triangle v2g input[3], inout TriangleStream<g2f> stream)
			{
				[unroll] for (int i = 0; i < 3; i++)
				{
					g2f o;
					o.positionCS = mul(unity_MatrixVP, float4(input[i].positionWS, 1.0));
					o.uv = input[i].uv;
					stream.Append(o);
				}
			}
			[earlydepthstencil]
			float4 frag(g2f i) : SV_Target
			{
				InterlockedAdd(_Counts[(uint)i.positionCS.x], 1u);
				return float4(i.uv, 0.0, 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[earlydepthstencil] fout frag(g2f i)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}
}
