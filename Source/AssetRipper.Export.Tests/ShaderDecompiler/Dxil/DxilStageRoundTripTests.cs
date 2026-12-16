using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Geometry, hull and domain programs compiled with DXC: each is decompiled from its DXIL, written with its pipeline,
/// compiled again with DXC and with FXC, and the DXC program is compared with the original DXIL.
/// </summary>
internal class DxilStageRoundTripTests
{
	// The registers are explicit, because DXC gives registers only to the resources a stage uses, and the round trip has no
	// Unity parameters that would tell constant buffers of different stages apart by name.
	private const string GeometryDeclarations = """
		cbuffer UnityPerMaterial : register(b0) { float4 _BaseColor; float _Extrude; int _Segments; };
		cbuffer UnityPerFrame : register(b1) { float4x4 unity_MatrixVP; };
		struct appdata { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct v2g { float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; };
		v2g vert(appdata v) { v2g o; o.positionWS = v.positionOS.xyz; o.normalWS = v.normalOS; o.uv = v.uv; return o; }
		""";

	private const string TessellationDeclarations = """
		cbuffer UnityPerMaterial : register(b0) { float4 _BaseColor; float _TessFactor; float _Displace; };
		cbuffer UnityPerFrame : register(b1) { float4x4 unity_MatrixVP; };
		Texture2D _MainTex : register(t0); SamplerState sampler_MainTex : register(s0);
		struct appdata { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct ControlPoint { float3 positionOS : INTERNALTESSPOS; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float height : TEXCOORD1; };
		ControlPoint vert(appdata v) { ControlPoint o; o.positionOS = v.positionOS.xyz; o.normalOS = v.normalOS; o.uv = v.uv; return o; }
		float4 frag(Varyings i) : SV_Target { return _BaseColor * i.height + i.uv.xyxy; }
		""";

	[Test]
	public async Task GeometryProgramWithStripsAndThePrimitiveIdIsDecompiled()
	{
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunGeometry(GeometryDeclarations + """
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
			""");
		UsilStageInfo? info = result.Programs["geom"].StageInfo;

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["geom"].UnsupportedInstructions).IsEmpty();
			await Assert.That(info?.InputPrimitive).IsEqualTo("triangle");
			await Assert.That(info?.InputVertexCount).IsEqualTo(3);
			await Assert.That(info?.MaxVertexCount).IsEqualTo(9);
			await Assert.That(info?.OutputStreamType).IsEqualTo("TriangleStream");
			await Assert.That(info?.InstanceCount).IsEqualTo(0);
			await Assert.That(result.Hlsl).Contains("[maxvertexcount(9)]");
			await Assert.That(result.Hlsl).Contains("void geom(triangle v2g i[3], uint vPrim : SV_PrimitiveID, inout TriangleStream<g2f> stream)");
			await Assert.That(result.Hlsl).Contains("stream.RestartStrip();");
			await DxilStageChainRoundTrip.AssertSameStage(result, "geom", 0.95, DxilOpCode.EmitStream, DxilOpCode.CutStream, DxilOpCode.PrimitiveID);
			await DxilStageChainRoundTrip.AssertSameStage(result, "vert", 0.95);
			await DxilStageChainRoundTrip.AssertSameStage(result, "frag", 0.95);
		}
	}

	[Test]
	public async Task InstancedGeometryProgramReadsTheVertexOfItsInstance()
	{
		// The vertex index comes from the instance ID, so the input is read with a relative index.
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunGeometry(GeometryDeclarations + """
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
			await Assert.That(result.Programs["geom"].StageInfo?.InstanceCount).IsEqualTo(3);
			await Assert.That(result.Hlsl).Contains("[instance(3)]");
			await Assert.That(result.Hlsl).Contains("uint vGSInstanceID : SV_GSInstanceID");
			await Assert.That(result.Hlsl).Contains("inout LineStream<g2f> stream");
			await Assert.That(result.Hlsl).Contains("geom_icp0(i, vGSInstanceID)");
			await DxilStageChainRoundTrip.AssertSameStage(result, "geom", 0.95, DxilOpCode.EmitStream, DxilOpCode.GSInstanceID);
		}
	}

	[Test]
	public async Task GeometryProgramThatEmitsAndCutsPointsFromAdjacentInputsIsDecompiled()
	{
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunGeometry(GeometryDeclarations + """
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
			await DxilStageChainRoundTrip.AssertSameStage(result, "geom", 0.95, DxilOpCode.EmitStream, DxilOpCode.CutStream);
		}
	}

	[Test]
	public async Task GeometryProgramWithSeveralStreamsKeepsTheirStreams()
	{
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunGeometry(GeometryDeclarations + """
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
			await Assert.That(result.Programs["geom"].StageInfo?.Streams).IsEquivalentTo(new[] { 0, 1 });
			await Assert.That(result.Hlsl).Contains("inout PointStream<g2f_stream1> stream1");
			await Assert.That(result.Hlsl).Contains("stream1.Append(o1);");
			await Assert.That(result.Hlsl).Contains("stream1.RestartStrip();");
			await DxilStageChainRoundTrip.AssertSameStage(result, "geom", 0.95, DxilOpCode.EmitStream, DxilOpCode.CutStream);
		}
	}

	[Test]
	public async Task TriangleTessellationWithAPatchConstantFunctionIsDecompiled()
	{
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunTessellation(TessellationDeclarations + """
			struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
			Factors patchConstants(InputPatch<ControlPoint, 3> patch, uint patchId : SV_PrimitiveID)
			{
				float3 center = (patch[0].positionOS + patch[1].positionOS + patch[2].positionOS) / 3.0;
				float factor = _TessFactor * (1.0 + 0.5 * saturate(center.y + 0.5));
				factor = (patchId & 1u) != 0u ? factor : max(1.0, factor * 0.75);
				Factors o;
				o.edge[0] = factor; o.edge[1] = factor * 0.5; o.edge[2] = factor; o.inside = factor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("fractional_odd")]
			[patchconstantfunc("patchConstants")]
			[maxtessfactor(32.0)]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[domain("tri")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 3> patch, float3 b : SV_DomainLocation)
			{
				float3 positionOS = patch[0].positionOS * b.x + patch[1].positionOS * b.y + patch[2].positionOS * b.z;
				float3 normalOS = normalize(patch[0].normalOS * b.x + patch[1].normalOS * b.y + patch[2].normalOS * b.z);
				float2 uv = patch[0].uv * b.x + patch[1].uv * b.y + patch[2].uv * b.z;
				float height = _MainTex.SampleLevel(sampler_MainTex, uv, 0).g;
				positionOS += normalOS * (height - 0.5) * _Displace;
				Varyings o;
				o.positionCS = mul(unity_MatrixVP, float4(positionOS, 1.0));
				o.uv = uv;
				o.height = height + factors.inside * 0.0001 + factors.edge[1] * 0.001;
				return o;
			}
			""");
		UsilStageInfo? hull = result.Programs["hull"].StageInfo;
		UsilStageInfo? domain = result.Programs["domain"].StageInfo;

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Programs["domain"].UnsupportedInstructions).IsEmpty();
			await Assert.That(hull?.Phases.Count).IsEqualTo(1);
			await Assert.That(hull?.Domain).IsEqualTo("tri");
			await Assert.That(hull?.Partitioning).IsEqualTo("fractional_odd");
			await Assert.That(hull?.OutputTopology).IsEqualTo("triangle_cw");
			await Assert.That(hull?.InputControlPointCount).IsEqualTo(3);
			await Assert.That(hull?.OutputControlPointCount).IsEqualTo(3);
			await Assert.That(hull?.MaxTessFactor).IsEqualTo(32f);
			await Assert.That(domain?.Domain).IsEqualTo("tri");
			await Assert.That(domain?.InputControlPointCount).IsEqualTo(3);
			await Assert.That(result.Hlsl).Contains("float tessfactor[3] : SV_TessFactor;");
			await Assert.That(result.Hlsl).Contains("float insidetessfactor : SV_InsideTessFactor;");
			await Assert.That(result.Hlsl).Contains("[patchconstantfunc(\"hull_patchconstants\")]");
			await Assert.That(result.Hlsl).Contains("float3 vDomain : SV_DomainLocation");
			// The copies of the control point's members read whole rows.
			await Assert.That(result.Hlsl).Contains("out0.xyz = hull_icp0(ip, vOutputControlPointID).xyz;");
			await DxilStageChainRoundTrip.AssertSameStage(result, "hull", 0.95, DxilOpCode.StorePatchConstant, DxilOpCode.PrimitiveID, DxilOpCode.OutputControlPointID);
			await DxilStageChainRoundTrip.AssertSameStage(result, "domain", 0.95, DxilOpCode.LoadPatchConstant, DxilOpCode.DomainLocation, DxilOpCode.SampleLevel);
		}
	}

	[Test]
	public async Task TrianglePatchConstantsPackedBesideTheFactorsKeepTheFactorArray()
	{
		// PN triangles: DXC packs the float3 control points into the xyz of the factor rows, so the signature lists them
		// between the factors, and DXC compiles the factors only as one array.
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunTessellation(TessellationDeclarations + """
			struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; float3 b210 : POSITION3; float3 b120 : POSITION4; };
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor * 0.5; o.edge[2] = _TessFactor; o.inside = _TessFactor;
				o.b210 = (2.0 * patch[0].positionOS + patch[1].positionOS - dot(patch[1].positionOS - patch[0].positionOS, patch[0].normalOS) * patch[0].normalOS) / 3.0;
				o.b120 = (2.0 * patch[1].positionOS + patch[0].positionOS - dot(patch[0].positionOS - patch[1].positionOS, patch[1].normalOS) * patch[1].normalOS) / 3.0;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("fractional_odd")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[domain("tri")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 3> patch, float3 b : SV_DomainLocation)
			{
				float3 positionOS = patch[0].positionOS * b.x + patch[1].positionOS * b.y + patch[2].positionOS * b.z
					+ factors.b210 * b.x * b.y + factors.b120 * b.y * b.y;
				Varyings o;
				o.positionCS = mul(unity_MatrixVP, float4(positionOS, 1.0));
				o.uv = patch[0].uv * b.x + patch[1].uv * b.y + patch[2].uv * b.z;
				o.height = factors.edge[1] * 0.001;
				return o;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].StageInfo?.PatchConstants.Select(e => e.Type)).IsEquivalentTo(
				new[] { "SV_TessFactor", "POSITION3", "SV_TessFactor1", "POSITION4", "SV_TessFactor2", "SV_InsideTessFactor" });
			await Assert.That(result.Hlsl).Contains("float tessfactor[3] : SV_TessFactor;");
			await Assert.That(result.Hlsl).Contains("float3 position3 : POSITION3;");
			await Assert.That(result.Hlsl).DoesNotContain("SV_TessFactor1");
			await DxilStageChainRoundTrip.AssertSameStage(result, "hull", 0.95, DxilOpCode.StorePatchConstant);
			await DxilStageChainRoundTrip.AssertSameStage(result, "domain", 0.95, DxilOpCode.LoadPatchConstant, DxilOpCode.DomainLocation);
		}
	}

	[Test]
	public async Task QuadPatchConstantPackedBesideTheFactorsKeepsTheFactorArrays()
	{
		// The float3 takes the xyz of the first edge factor's row.
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunTessellation(TessellationDeclarations + """
			struct Factors { float edge[4] : SV_TessFactor; float inside[2] : SV_InsideTessFactor; float3 center : TEXCOORD5; };
			Factors patchConstants(InputPatch<ControlPoint, 4> patch, uint patchId : SV_PrimitiveID)
			{
				Factors o;
				[unroll] for (int i = 0; i < 4; i++)
				{
					o.edge[i] = max(1.0, _TessFactor + patch[i].uv.x);
				}
				o.inside[0] = (o.edge[0] + o.edge[2]) * 0.5;
				o.inside[1] = (o.edge[1] + o.edge[3]) * 0.5;
				o.center = patch[patchId & 3u].positionOS;
				return o;
			}
			[domain("quad")]
			[outputcontrolpoints(4)]
			[outputtopology("triangle_ccw")]
			[partitioning("fractional_even")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 4> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[domain("quad")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 4> patch, float2 b : SV_DomainLocation)
			{
				float3 top = lerp(patch[0].positionOS, patch[1].positionOS, b.x);
				float3 bottom = lerp(patch[3].positionOS, patch[2].positionOS, b.x);
				Varyings o;
				o.positionCS = mul(unity_MatrixVP, float4(lerp(top, bottom, b.y) + factors.center * factors.edge[2] * factors.inside[0], 1.0));
				o.uv = b;
				o.height = factors.inside[1];
				return o;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].StageInfo?.PatchConstants[1].Type).IsEqualTo("TEXCOORD5");
			await Assert.That(result.Hlsl).Contains("float tessfactor[4] : SV_TessFactor;");
			await Assert.That(result.Hlsl).Contains("float insidetessfactor[2] : SV_InsideTessFactor;");
			await Assert.That(result.Hlsl).Contains("float3 texcoord5 : TEXCOORD5;");
			await DxilStageChainRoundTrip.AssertSameStage(result, "hull", 0.95, DxilOpCode.StorePatchConstant, DxilOpCode.PrimitiveID);
			await DxilStageChainRoundTrip.AssertSameStage(result, "domain", 0.95, DxilOpCode.LoadPatchConstant, DxilOpCode.DomainLocation);
		}
	}

	[Test]
	public async Task QuadTessellationThatReadsTheOutputControlPointsIsDecompiled()
	{
		// The control point function computes its outputs, and the patch constant function reads them through the OutputPatch.
		DxilStageChainRoundTrip.Result result = DxilStageChainRoundTrip.RunTessellation(TessellationDeclarations + """
			struct Factors { float edge[4] : SV_TessFactor; float inside[2] : SV_InsideTessFactor; };
			Factors patchConstants(InputPatch<ControlPoint, 4> patch, const OutputPatch<ControlPoint, 4> computed)
			{
				Factors o;
				[unroll] for (int i = 0; i < 4; i++)
				{
					o.edge[i] = _TessFactor * (1.0 + abs(computed[i].positionOS.x - patch[i].positionOS.x));
				}
				o.inside[0] = (o.edge[0] + o.edge[2]) * 0.5;
				o.inside[1] = (o.edge[1] + o.edge[3]) * 0.5;
				return o;
			}
			[domain("quad")]
			[outputcontrolpoints(4)]
			[outputtopology("triangle_ccw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 4> patch, uint id : SV_OutputControlPointID)
			{
				ControlPoint o = patch[id];
				o.positionOS += o.normalOS * _Displace;
				return o;
			}
			[domain("quad")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 4> patch, float2 b : SV_DomainLocation)
			{
				float3 top = lerp(patch[0].positionOS, patch[1].positionOS, b.x);
				float3 bottom = lerp(patch[3].positionOS, patch[2].positionOS, b.x);
				Varyings o;
				o.positionCS = mul(unity_MatrixVP, float4(lerp(top, bottom, b.y), 1.0));
				o.uv = b;
				o.height = factors.inside[1];
				return o;
			}
			""");
		UsilStageInfo? hull = result.Programs["hull"].StageInfo;

		using (Assert.Multiple())
		{
			await Assert.That(hull?.Domain).IsEqualTo("quad");
			await Assert.That(hull?.Partitioning).IsEqualTo("integer");
			await Assert.That(hull?.OutputTopology).IsEqualTo("triangle_ccw");
			await Assert.That(hull?.HasControlPointPhase).IsTrue();
			await Assert.That(result.Hlsl).Contains("float tessfactor[4] : SV_TessFactor;");
			await Assert.That(result.Hlsl).Contains("float insidetessfactor[2] : SV_InsideTessFactor;");
			await Assert.That(result.Hlsl).Contains("void hull_fork0(InputPatch<v2h, 4> ip, OutputPatch<v2h, 4> op, inout float4 pc[6])");
			await Assert.That(result.Hlsl).Contains("float2 vDomain : SV_DomainLocation");
			await DxilStageChainRoundTrip.AssertSameStage(result, "hull", 0.95, DxilOpCode.StorePatchConstant, DxilOpCode.LoadOutputControlPoint, DxilOpCode.OutputControlPointID);
			await DxilStageChainRoundTrip.AssertSameStage(result, "domain", 0.95, DxilOpCode.LoadPatchConstant, DxilOpCode.DomainLocation);
		}
	}
}
