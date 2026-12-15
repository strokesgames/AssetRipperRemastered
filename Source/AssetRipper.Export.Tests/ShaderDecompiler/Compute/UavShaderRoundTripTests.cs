using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Round trips of vertex and fragment programs that use views, raw and structured buffers and atomics.
/// </summary>
internal class UavShaderRoundTripTests
{
	private const string PassThroughVertex = """
		struct v2f { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; };
		v2f vert(float4 p : POSITION, float4 uv : TEXCOORD0) { v2f o; o.pos = p; o.uv = uv; return o; }
		""";

	[Test]
	public async Task FragmentAtomicsAndEarlyDepthStencilRoundTrip()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float4 _BaseColor; };
			RWStructuredBuffer<uint> _PixelCounters : register(u1);
			RWTexture2D<float4> _PixelLog : register(u2);
			[earlydepthstencil]
			float4 frag(v2f i) : SV_Target
			{
				uint2 pixel = (uint2)i.pos.xy;
				uint previous;
				InterlockedAdd(_PixelCounters[0], 1u, previous);
				InterlockedMax(_PixelCounters[1], pixel.x + pixel.y * 4096u);
				if ((pixel.x & 7u) == 0u && (pixel.y & 7u) == 0u)
				{
					_PixelLog[pixel >> 3] = float4(i.uv.xy, (float)(previous & 1023u) / 1023.0, 1.0);
				}
				return float4(_BaseColor.rgb * (0.5 + 0.5 * i.uv.x), 1.0);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[earlydepthstencil] fout frag(");
			await Assert.That(result.Hlsl).Contains("InterlockedAdd(_PixelCounters[0u].data[0], 1u, atomic");
			await Assert.That(result.Hlsl).Contains("RWStructuredBuffer<_PixelCounters_Element> _PixelCounters : register(u1);");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task VertexProgramReadsAttributesFromRawBuffers()
	{
		// VFX Graph outputs read particle attributes from a ByteAddressBuffer by particle index.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			ByteAddressBuffer attributeBuffer;
			StructuredBuffer<uint> indirectBuffer;
			struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; };
			v2f vert(uint id : SV_VertexID)
			{
				uint index = indirectBuffer[id >> 2];
				float3 position = asfloat(attributeBuffer.Load3(index * 12u));
				float size = asfloat(attributeBuffer.Load(index * 4u + 4096u));
				float4 color = asfloat(attributeBuffer.Load4(index * 16u + 8192u));
				v2f o;
				o.pos = float4(position + float3(id & 1u, (id >> 1) & 1u, 0) * size, 1.0);
				o.color = color;
				return o;
			}
			float4 frag(v2f i) : SV_Target { return i.color; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("attributeBuffer.Load3(");
			await Assert.That(result.Hlsl).Contains("attributeBuffer.Load(");
			await AssertSameProgram(result.Vertex, result.Hlsl);
		}
	}

	[Test]
	public async Task FragmentReadsAndWritesStructuredViews()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			struct Sample { float4 color; uint count; };
			RWStructuredBuffer<Sample> _Samples : register(u1);
			float4 frag(v2f i) : SV_Target
			{
				uint index = (uint)i.pos.x + (uint)i.pos.y * 1024u;
				Sample previous = _Samples[index];
				previous.color += i.uv;
				previous.count += 1u;
				_Samples[index] = previous;
				return previous.color / previous.count;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_Samples[");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task AtomicsInLoopsAndConditionsStayBranches()
	{
		// A spin lock like HDRP's quad overdraw debug view: unrolling the loop would flatten the atomics, which the compiler rejects.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			RWStructuredBuffer<uint> _Lock : register(u1);
			RWStructuredBuffer<uint> _Count : register(u2);
			float4 frag(v2f i, uint prim : SV_PrimitiveID) : SV_Target
			{
				uint id = prim + 1;
				bool done = false;
				int locked = 0;
				[allow_uav_condition] for (int k = 0; k < 16; k++)
				{
					if (!done)
					{
						uint previous;
						InterlockedCompareExchange(_Lock[(uint)i.pos.x], 0, id, previous);
						if (previous == 0)
						{
							locked++;
							InterlockedExchange(_Lock[(uint)i.pos.x], 0, previous);
							done = true;
						}
					}
				}
				if (locked != 0)
				{
					InterlockedAdd(_Count[0], 1);
				}
				return locked;
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("[loop] while (true) {");
			await Assert.That(result.Hlsl).Contains("[branch] if (");
			await Assert.That(result.Fragment.InterfaceMatches).IsTrue().Because(string.Join("; ", result.Fragment.Mismatches));
			await Assert.That(result.Fragment.OpcodeSimilarity).IsGreaterThanOrEqualTo(0.9);
		}
	}

	[Test]
	public async Task SamplePositionsOfTexturesAndTheRenderTargetRoundTrip()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			Texture2DMS<float4> _DepthMS;
			float4 frag(v2f i) : SV_Target
			{
				int index = (int)i.uv.x;
				return float4(_DepthMS.GetSamplePosition(index), GetRenderTargetSamplePosition(index + 1).yx);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("_DepthMS.GetSamplePosition(");
			await Assert.That(result.Hlsl).Contains("GetRenderTargetSamplePosition(");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task FragmentWithoutOutputsReturnsNothing()
	{
		// HDRP's debug passes only count pixels in a view, and depth-only passes write no color.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			RWStructuredBuffer<uint> _Counts : register(u1);
			void frag(v2f i)
			{
				InterlockedAdd(_Counts[(uint)i.pos.x], 1u);
			}
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("void frag(v2f i)");
			await Assert.That(result.Hlsl).DoesNotContain("struct fout");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	[Test]
	public async Task OneElementArraysAreIndexed()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run(PassThroughVertex + """
			cbuffer UnityPerMaterial { float4 _Params; float4 _Params1[1]; float4 _Params2[2]; };
			float4 frag(v2f i) : SV_Target { return _Params * i.uv + _Params1[0].yxzw + _Params2[1]; }
			""");

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).Contains("float4 _Params1[1];");
			await Assert.That(result.Hlsl).Contains("_Params1[0].yxzw");
			await AssertSameProgram(result.Fragment, result.Hlsl);
		}
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}
