using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Geometry;

/// <summary>
/// Compiles pipelines with hull and domain shaders, decompiles every stage, compiles the output again and checks that
/// each stage matches its original program.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere.
/// </remarks>
internal class TessellationRoundTripTests
{
	private const string TriangleDeclarations = """
		cbuffer UnityPerMaterial { float4 _BaseColor; float _TessFactor; float _Displace; };
		cbuffer UnityPerFrame { float4x4 unity_MatrixVP; };
		Texture2D _MainTex; SamplerState sampler_MainTex;
		struct appdata { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct ControlPoint { float3 positionOS : INTERNALTESSPOS; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
		struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
		struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float height : TEXCOORD1; };
		ControlPoint vert(appdata v) { ControlPoint o; o.positionOS = v.positionOS.xyz; o.normalOS = v.normalOS; o.uv = v.uv; return o; }
		float4 frag(Varyings i) : SV_Target { return _BaseColor * i.height + i.uv.xyxy; }
		""";

	private const string TriangleDomain = """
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
			o.height = height + factors.inside * 0.0001;
			return o;
		}
		""";

	[Test]
	public async Task TriangleDomainWithPassThroughControlPointsKeepsEveryStage()
	{
		// The control point function only copies its input, so the hull program has no control point phase.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			Factors patchConstants(InputPatch<ControlPoint, 3> patch, uint patchId : SV_PrimitiveID)
			{
				float3 center = (patch[0].positionOS + patch[1].positionOS + patch[2].positionOS) / 3.0;
				float factor = _TessFactor * (1.0 + 0.5 * saturate(center.y + 0.5));
				factor = (patchId & 1u) != 0u ? factor : max(1.0, factor * 0.75);
				Factors o;
				o.edge[0] = factor; o.edge[1] = factor; o.edge[2] = factor; o.inside = factor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("fractional_odd")]
			[patchconstantfunc("patchConstants")]
			[maxtessfactor(32.0)]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].StageInfo?.HasControlPointPhase).IsFalse();
			await Assert.That(result.Hlsl).Contains("[partitioning(\"fractional_odd\")]");
			await Assert.That(result.Hlsl).Contains("[maxtessfactor(32.0)]");
			await Assert.That(result.Hlsl).Contains("[patchconstantfunc(\"hull_patchconstants\")]");
			await Assert.That(result.Hlsl).Contains("return ip[vOutputControlPointID];");
			await Assert.That(result.Hlsl).Contains("uint vPrim : SV_PrimitiveID");
			await Assert.That(result.Hlsl).Contains("float3 vDomain : SV_DomainLocation");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task QuadDomainForkPhaseWithInstancesKeepsItsRelativeOutputs()
	{
		// The edge factors become one fork phase with four instances that writes o[vForkInstanceID].
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation("""
			cbuffer UnityPerMaterial { float _EdgeFactor; float _InsideFactor; float _Bulge; };
			struct appdata { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
			struct ControlPoint { float3 positionOS : INTERNALTESSPOS; float2 uv : TEXCOORD0; float weight : TEXCOORD1; };
			struct Factors { float edge[4] : SV_TessFactor; float inside[2] : SV_InsideTessFactor; };
			struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
			ControlPoint vert(appdata v) { ControlPoint o; o.positionOS = v.positionOS.xyz; o.uv = v.uv; o.weight = 1.0; return o; }
			Factors quadFactors(InputPatch<ControlPoint, 4> patch)
			{
				Factors o;
				[unroll] for (int i = 0; i < 4; i++) { o.edge[i] = _EdgeFactor + i; }
				o.inside[0] = _InsideFactor;
				o.inside[1] = _InsideFactor + 1.0;
				return o;
			}
			[domain("quad")]
			[outputcontrolpoints(4)]
			[outputtopology("triangle_ccw")]
			[partitioning("integer")]
			[patchconstantfunc("quadFactors")]
			ControlPoint hull(InputPatch<ControlPoint, 4> patch, uint id : SV_OutputControlPointID)
			{
				ControlPoint o = patch[id];
				o.weight = 0.5 + 0.5 * frac(id * 0.37 + patch[0].uv.x);
				return o;
			}
			[domain("quad")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 4> patch, float2 location : SV_DomainLocation)
			{
				float3 bottom = lerp(patch[0].positionOS, patch[1].positionOS, location.x);
				float3 top = lerp(patch[3].positionOS, patch[2].positionOS, location.x);
				float3 positionOS = lerp(bottom, top, location.y);
				positionOS.z -= sin(location.x * 3.14159) * sin(location.y * 3.14159) * _Bulge * patch[0].weight;
				Varyings o;
				o.positionCS = float4(positionOS, 1.0);
				o.uv = lerp(patch[0].uv, patch[2].uv, location);
				return o;
			}
			float4 frag(Varyings i) : SV_Target { return float4(i.uv, 0.0, 1.0); }
			""");

		UsilStageInfo? info = result.Programs["hull"].StageInfo;
		using (Assert.Multiple())
		{
			await Assert.That(info?.HasControlPointPhase).IsTrue();
			await Assert.That(info?.Phases.Any(p => p.InstanceCount == 4)).IsTrue();
			await Assert.That(result.Hlsl).Contains("[unroll] for (uint f = 0u; f < 4u; f++)");
			await Assert.That(result.Hlsl).Contains("uint vForkInstanceID, inout float4 pc[6]");
			await Assert.That(result.Hlsl).Contains("float2 vDomain : SV_DomainLocation");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task JoinPhaseReadsTheResultsOfTheForkPhases()
	{
		// The inside factor depends on the edge factors, so it is computed in a join phase that reads vpc.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			float EdgeFactor(float3 a, float3 b) { return max(1.0, distance(a, b) * _TessFactor); }
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = EdgeFactor(patch[1].positionOS, patch[2].positionOS);
				o.edge[1] = EdgeFactor(patch[2].positionOS, patch[0].positionOS);
				o.edge[2] = EdgeFactor(patch[0].positionOS, patch[1].positionOS);
				o.inside = (o.edge[0] + o.edge[1] + o.edge[2]) / 3.0;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_ccw")]
			[partitioning("fractional_even")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			""");

		UsilStageInfo? info = result.Programs["hull"].StageInfo;
		using (Assert.Multiple())
		{
			await Assert.That(info?.Phases.Any(p => p.IsJoin)).IsTrue();
			await Assert.That(result.Hlsl).Contains("void hull_join0(");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task PatchConstantsCanReadTheOutputControlPoints()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			Factors patchConstants(InputPatch<ControlPoint, 3> patch, const OutputPatch<ControlPoint, 3> outputs)
			{
				Factors o;
				float factor = _TessFactor * (1.0 + abs(outputs[0].uv.x - outputs[2].uv.y));
				o.edge[0] = factor; o.edge[1] = factor; o.edge[2] = factor; o.inside = factor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID)
			{
				ControlPoint o = patch[id];
				o.uv *= 2.0;
				return o;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("OutputPatch<v2h, 3> op");
			await Assert.That(result.Hlsl).Contains("#define hull_ocp2(op, k)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task IsolineDomainKeepsItsLineFactors()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation("""
			cbuffer UnityPerMaterial { float _Density; float _Detail; };
			struct appdata { float4 positionOS : POSITION; };
			struct ControlPoint { float3 positionOS : INTERNALTESSPOS; };
			struct Factors { float factors[2] : SV_TessFactor; };
			struct Varyings { float4 positionCS : SV_POSITION; };
			ControlPoint vert(appdata v) { ControlPoint o; o.positionOS = v.positionOS.xyz; return o; }
			Factors lineFactors(InputPatch<ControlPoint, 2> patch)
			{
				Factors o;
				o.factors[0] = _Density;
				o.factors[1] = _Detail * distance(patch[0].positionOS, patch[1].positionOS);
				return o;
			}
			[domain("isoline")]
			[outputcontrolpoints(2)]
			[outputtopology("line")]
			[partitioning("integer")]
			[patchconstantfunc("lineFactors")]
			ControlPoint hull(InputPatch<ControlPoint, 2> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[domain("isoline")]
			Varyings domain(Factors factors, OutputPatch<ControlPoint, 2> patch, float2 t : SV_DomainLocation)
			{
				Varyings o;
				o.positionCS = float4(lerp(patch[0].positionOS, patch[1].positionOS, t.x) + float3(0.0, t.y, 0.0), 1.0);
				return o;
			}
			float4 frag(Varyings i) : SV_Target { return 1.0; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[domain(\"isoline\")]");
			await Assert.That(result.Hlsl).Contains("[outputtopology(\"line\")]");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task ComparisonReportsADifferentPatchConstantSignature()
	{
		const string Hull = """
			struct ControlPoint { float3 positionOS : INTERNALTESSPOS; };
			struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; EXTRA };
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o = (Factors)0;
				o.edge[0] = 1.0; o.edge[1] = 2.0; o.edge[2] = 3.0; o.inside = 4.0;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			""";
		DxbcContainer original = ShaderRoundTrip.Compile(Hull.Replace("EXTRA", "float3 center : CENTER;", StringComparison.Ordinal), "hull", "hs_5_0");
		DxbcContainer changed = ShaderRoundTrip.Compile(Hull.Replace("EXTRA", string.Empty, StringComparison.Ordinal), "hull", "hs_5_0");

		ProgramMatch match = ProgramComparer.Compare(original, changed, ShaderRoundTrip.CreateParameters(original));

		using (Assert.Multiple())
		{
			await Assert.That(match.PatchConstantSignatureMatches).IsFalse();
			await Assert.That(match.InterfaceMatches).IsFalse();
			await Assert.That(match.Mismatches.Any(m => m.StartsWith("patch constant signature", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task DomainThatReadsNoControlPointsDeclaresNone()
	{
		// The domain program only uses the domain location and the patch constants, so it declares 0 input control points.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + """
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor * 0.5;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[domain("tri")]
			Varyings domain(Factors factors, float3 b : SV_DomainLocation)
			{
				Varyings o;
				o.positionCS = float4(b * 2.0 - 1.0, 1.0);
				o.uv = b.xy;
				o.height = factors.inside;
				return o;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["domain"].StageInfo?.InputControlPointCount).IsEqualTo(0);
			await Assert.That(result.Hlsl).Contains("domain(patchconstants patch, float3 vDomain : SV_DomainLocation)");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task ComparisonReportsDifferentTessellatorDeclarations()
	{
		const string Hull = """
			struct ControlPoint { float3 positionOS : INTERNALTESSPOS; };
			struct Factors { float edge[3] : SV_TessFactor; float inside : SV_InsideTessFactor; };
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = 1.0; o.edge[1] = 2.0; o.edge[2] = 3.0; o.inside = 4.0;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("PARTITIONING")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			""";
		DxbcContainer original = ShaderRoundTrip.Compile(Hull.Replace("PARTITIONING", "fractional_odd", StringComparison.Ordinal), "hull", "hs_5_0");
		DxbcContainer changed = ShaderRoundTrip.Compile(Hull.Replace("PARTITIONING", "integer", StringComparison.Ordinal), "hull", "hs_5_0");

		ProgramMatch same = ProgramComparer.Compare(original, original, ShaderRoundTrip.CreateParameters(original));
		ProgramMatch match = ProgramComparer.Compare(original, changed, ShaderRoundTrip.CreateParameters(original));

		using (Assert.Multiple())
		{
			await Assert.That(same.StageDeclarationsMatch).IsTrue();
			await Assert.That(match.StageDeclarationsMatch).IsFalse();
			await Assert.That(match.InterfaceMatches).IsFalse().Because("the signatures are the same, only the partitioning differs");
			await Assert.That(match.Mismatches.Any(m => m.StartsWith("stage declarations", StringComparison.Ordinal) && m.Contains("fractional_odd", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task ViewsThatOnlyAPatchConstantPhaseUsesAreDeclaredFromItsUses()
	{
		// The hull shader is written with the declarations of its control point program, which does not use the views.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			RWBuffer<uint> _PatchCounts : register(u1);
			AppendStructuredBuffer<uint> _PatchIds : register(u2);
			Factors patchConstants(InputPatch<ControlPoint, 3> patch, uint patchId : SV_PrimitiveID)
			{
				InterlockedAdd(_PatchCounts[patchId & 63u], 1u);
				_PatchIds.Append(patchId);
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].StageInfo?.Phases.Count ?? 0).IsGreaterThan(0);
			await Assert.That(result.Hlsl).Contains("RWBuffer<uint> _PatchCounts : register(u1);");
			await Assert.That(result.Hlsl).Contains("AppendStructuredBuffer<_PatchIds_Element> _PatchIds : register(u2);");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task AppendBufferOfSeveralHullProgramsIsAnAppendBufferInEach()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			AppendStructuredBuffer<uint> _Ids : register(u1);
			Factors patchConstants(InputPatch<ControlPoint, 3> patch, uint patchId : SV_PrimitiveID)
			{
				_Ids.Append(patchId);
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID)
			{
				_Ids.Append(id + 1000u);
				return patch[id];
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].UnsupportedInstructions).IsEmpty();
			await Assert.That(result.Hlsl).Contains("AppendStructuredBuffer<_Ids_Element> _Ids : register(u1);");
			await Assert.That(result.Hlsl.Split("_Ids.Append(").Length - 1).IsEqualTo(2);
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task AppendBufferThatAnotherHullProgramQueriesIsWrittenAsACounterAndReported()
	{
		// The size query in the patch constant phase is an access outside the control point program's Append group; DXBC
		// gives no other proof that the view is an append buffer, so it becomes a counter and the stage is partial.
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			AppendStructuredBuffer<uint> _Ids : register(u1);
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				uint count;
				uint stride;
				_Ids.GetDimensions(count, stride);
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor + count;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID)
			{
				_Ids.Append(id + 1000u);
				return patch[id];
			}
			""");

		const string Reason = "imm_atomic_alloc u1: another phase of the hull shader uses the view other than as the same append or consume buffer";
		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].UnsupportedInstructions.Count(u => u.StartsWith(Reason, StringComparison.Ordinal))).IsEqualTo(1);
			await Assert.That(result.Hlsl).Contains($"// ERROR: not decompiled exactly: {Reason}");
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_Ids_Element> _Ids : register(u1);");
			await Assert.That(result.Hlsl).Contains("_Ids.IncrementCounter()");
		}
	}

	[Test]
	public async Task SignedAtomicsOfTheControlPointProgramDeclareSignedElements()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			RWStructuredBuffer<int> _Lowest : register(u1);
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID)
			{
				ControlPoint o = patch[id];
				InterlockedMin(_Lowest[0], (int)(o.positionOS.y * 1000.0));
				return o;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Programs["hull"].StageInfo?.HasControlPointPhase).IsTrue();
			await Assert.That(result.Hlsl).Contains("int data[1];");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}

	[Test]
	public async Task TessellationFollowedByAGeometryShaderKeepsEveryStage()
	{
		StageChainRoundTrip.Result result = StageChainRoundTrip.RunTessellation(TriangleDeclarations + TriangleDomain + """
			Factors patchConstants(InputPatch<ControlPoint, 3> patch)
			{
				Factors o;
				o.edge[0] = _TessFactor; o.edge[1] = _TessFactor; o.edge[2] = _TessFactor; o.inside = _TessFactor;
				return o;
			}
			[domain("tri")]
			[outputcontrolpoints(3)]
			[outputtopology("triangle_cw")]
			[partitioning("integer")]
			[patchconstantfunc("patchConstants")]
			ControlPoint hull(InputPatch<ControlPoint, 3> patch, uint id : SV_OutputControlPointID) { return patch[id]; }
			[maxvertexcount(3)]
			void geom(triangle Varyings input[3], inout TriangleStream<Varyings> stream)
			{
				[unroll] for (int i = 0; i < 3; i++) { Varyings o = input[i]; o.height *= 2.0; stream.Append(o); }
			}
			""", withGeometry: true);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("d2g domain(");
			await Assert.That(result.Hlsl).Contains("void geom(triangle d2g i[3]");
			await StageChainRoundTrip.AssertSamePrograms(result);
		}
	}
}
