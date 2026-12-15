using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Programs with wave and quad operations, atomics, attribute evaluation and barriers, compiled with DXC, decompiled and
/// compiled again: with DXC when they need Shader Model 6, comparing the DXIL operations, and otherwise with FXC, comparing
/// the DXBC instructions with FXC's program for the original source.
/// </summary>
internal class DxilIntrinsicRoundTripTests
{
	private const string WaveSource = """
		Texture2D t : register(t0);
		SamplerState s : register(s0);
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			float l = t.Sample(s, uv).x;
			uint u = asuint(l);
			int i = (int)(l * 100) - 50;
			float sum = WaveActiveSum(l) + WaveActiveProduct(l) + WaveActiveMin(l) + WaveActiveMax(l);
			int imin = WaveActiveMin(i);
			uint umax = WaveActiveMax(u);
			float prefix = WavePrefixSum(l) + WavePrefixProduct(l);
			uint bits = WaveActiveBitAnd(u) ^ WaveActiveBitOr(u >> 3) ^ WaveActiveBitXor(u >> 7);
			uint4 ballot = WaveActiveBallot(l > 0.5);
			uint counts = WaveActiveCountBits(l > 0.25) + WavePrefixCountBits(l > 0.75);
			bool vote = WaveActiveAnyTrue(l > 0.9) && WaveActiveAllTrue(l > 0.1) && WaveActiveAllEqual(u) && WaveIsFirstLane();
			float lanes = WaveReadLaneAt(l, (WaveGetLaneIndex() + 1) % WaveGetLaneCount()) + WaveReadLaneFirst(l);
			float quad = QuadReadAcrossX(l) + QuadReadAcrossY(l) + QuadReadAcrossDiagonal(l) + QuadReadLaneAt(l, 2);
			return float4(sum + prefix + quad + lanes, (float)(bits ^ ballot.x ^ ballot.y ^ counts), (float)imin + (float)umax, vote ? 1 : 0);
		}
		""";

	private const string AtomicSource = """
		RWStructuredBuffer<uint> counters : register(u1);
		RWByteAddressBuffer raw : register(u2);
		RWTexture2D<uint> grid : register(u3);
		RWBuffer<int> signedBuffer : register(u4);
		float4 frag(float4 position : SV_Position) : SV_Target
		{
			uint2 p = (uint2)position.xy;
			uint previous;
			InterlockedAdd(counters[0], 1u, previous);
			InterlockedMax(counters[1], p.x);
			InterlockedOr(counters[p.y & 7], 4u);
			uint exchanged;
			InterlockedExchange(counters[2], p.y, exchanged);
			uint compared;
			InterlockedCompareExchange(counters[3], 5u, p.x, compared);
			InterlockedCompareStore(counters[4], 6u, p.y);
			int rawMinimum;
			raw.InterlockedMin(16, (int)p.x - 100, rawMinimum);
			raw.InterlockedXor(p.y * 4, p.x);
			InterlockedAnd(grid[p], 0xF0u);
			InterlockedMin(signedBuffer[p.x], -(int)p.y);
			return float4(previous, exchanged, compared, rawMinimum);
		}
		""";

	private const string EvaluateSource = """
		struct Varyings
		{
			float4 position : SV_Position;
			noperspective float2 screen : TEXCOORD0;
			centroid float2 uv : TEXCOORD1;
			float3 tint : TEXCOORD2;
		};
		Texture2DMS<float4> multisampled : register(t0);
		float4 frag(Varyings input, uint sampleIndex : SV_SampleIndex) : SV_Target
		{
			float3 atSample = EvaluateAttributeAtSample(input.tint, sampleIndex);
			float2 atCentroid = EvaluateAttributeCentroid(input.uv);
			float3 snapped = EvaluateAttributeSnapped(input.tint, int2(1, -1));
			uint samples = GetRenderTargetSampleCount();
			float2 position = GetRenderTargetSamplePosition(sampleIndex) + multisampled.GetSamplePosition(sampleIndex);
			return float4(atSample + snapped, samples) + float4(atCentroid + input.screen, position);
		}
		""";

	private const string BarrierSource = """
		RWTexture2D<float4> log : register(u1);
		float4 frag(float4 position : SV_Position) : SV_Target
		{
			uint2 p = (uint2)position.xy;
			log[p] = float4(position.xy, 0, 1);
			DeviceMemoryBarrier();
			return log[p + uint2(1, 0)];
		}
		""";

	private const string ViewLoadSource = """
		struct Item { float3 color; uint count; };
		RWStructuredBuffer<Item> items : register(u1);
		RWByteAddressBuffer raw : register(u2);
		float4 frag(float4 position : SV_Position) : SV_Target
		{
			uint i = (uint)position.x & 15u;
			Item item = items[i];
			uint4 words = raw.Load4(i * 16u);
			uint previous;
			InterlockedAdd(items[i].count, 1u, previous);
			return float4(item.color, asfloat(words.x)) + (float)(previous + words.w);
		}
		""";

	private const string RasterizerInputSource = """
		struct Varyings
		{
			float4 position : SV_Position;
			float2 uv : TEXCOORD0;
			nointerpolation uint id : TEXCOORD1;
		};
		float4 frag(Varyings input, uint sampleIndex : SV_SampleIndex, bool frontFace : SV_IsFrontFace, uint primitiveId : SV_PrimitiveID, uint coverage : SV_Coverage) : SV_Target
		{
			return float4(input.uv, (float)(sampleIndex + primitiveId + input.id + countbits(coverage)), frontFace ? 1.0 : 0.5);
		}
		""";

	private const string DoubleSource = """
		cbuffer Data : register(b0) { double scale; double offset; float bias; uint count; };
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
		{
			double x = (double)uv.x * scale + offset;
			double y = (double)uv.y / scale - (double)(int)count;
			double z = max(abs(x), y);
			double w = x < y ? fma(x, y, z) : z * 0.5;
			for (uint i = 0; i < count; i++)
			{
				w = w * x + 1.0;
			}
			int whole = (int)w;
			uint words = asuint(bias) + (uint)y;
			return float4((float)x, (float)w, (float)whole, (float)words);
		}
		""";

	private const string ResourceArraySource = """
		Texture2D textures[4] : register(t0);
		SamplerState linearSampler : register(s0);
		float4 frag(float4 position : SV_Position, float2 uv : TEXCOORD0, nointerpolation uint index : TEXCOORD1) : SV_Target
		{
			float4 sampled = textures[index & 3u].Sample(linearSampler, uv);
			float4 loaded = textures[NonUniformResourceIndex((index + 1u) & 3u)].Load(int3(position.xy, 0));
			return sampled + loaded;
		}
		""";

	private const string Int64Source = """
		cbuffer Data : register(b0) { uint2 seedWords; uint count; uint padding; };
		float4 frag(float4 position : SV_Position) : SV_Target
		{
			uint64_t seed = ((uint64_t)seedWords.y << 32) | seedWords.x;
			int64_t offset = (int64_t)(int)position.x - 1000;
			for (uint i = 0; i < count; i++)
			{
				seed = seed * 6364136223846793005ull + 1442695040888963407ull;
			}
			uint64_t mixed = (seed >> 33) ^ (uint64_t)offset;
			bool smaller = (int64_t)mixed < offset;
			return float4((float)(uint)mixed, (float)(uint)(mixed >> 32), smaller ? 1.0 : 0.0, (float)(offset / 3));
		}
		""";

	[Test]
	public async Task WaveAndQuadOperationsCompileWithDxcToTheSameOperations()
	{
		byte[] original = DxilRoundTrip.CompileDxil(WaveSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		DxcCompiler.Result recompiled = DxcCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_6_0");
		await Assert.That(recompiled.Success).IsTrue().Because($"{recompiled.Messages}\n{hlsl}");

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "QuadShuffle", "WaveBallot", "WaveBasic", "WaveMath", "WaveVote" });
			await Assert.That(WaveOperations(recompiled.Program)).IsEquivalentTo(WaveOperations(original)).Because(hlsl);
		}
	}

	[Test]
	public async Task AtomicsCompileWithFxcToTheAtomicsOfTheOriginalSource()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(AtomicSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		ProgramMatch match = CompareWithFxc(AtomicSource, hlsl);
		DxcCompiler.Result recompiled = DxcCompiler.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_6_0");

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(match.OpcodeDifferences.Keys.Where(k => k.Contains("atomic", StringComparison.Ordinal))).IsEmpty().Because(hlsl);
			await Assert.That(DxilRoundTrip.CountOperations(recompiled.Program).GetValueOrDefault(DxilOpCode.AtomicBinOp))
				.IsEqualTo(DxilRoundTrip.CountOperations(original).GetValueOrDefault(DxilOpCode.AtomicBinOp));
			await Assert.That(DxilRoundTrip.CountOperations(recompiled.Program).GetValueOrDefault(DxilOpCode.AtomicCompareExchange))
				.IsEqualTo(DxilRoundTrip.CountOperations(original).GetValueOrDefault(DxilOpCode.AtomicCompareExchange));
		}
	}

	[Test]
	public async Task AttributeEvaluationAndSamplePositionsCompileWithFxcToTheOriginalInstructions()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(EvaluateSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		ProgramMatch match = CompareWithFxc(EvaluateSource, hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).IsEmpty();
			await Assert.That(match.OpcodeDifferences.Keys.Where(k => k.StartsWith("eval", StringComparison.Ordinal) || k.StartsWith("sample", StringComparison.Ordinal)))
				.IsEmpty().Because(hlsl);
		}
	}

	[Test]
	public async Task ABarrierBetweenViewAccessesCompilesWithFxcToTheOriginalInstructions()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(BarrierSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		ProgramMatch match = CompareWithFxc(BarrierSource, hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(match.OpcodeDifferences.Keys.Where(k => k.StartsWith("sync", StringComparison.Ordinal) || k.Contains("uav", StringComparison.Ordinal)))
				.IsEmpty().Because(hlsl);
		}
	}

	[Test]
	public async Task LoadsAndAtomicsOnStructuredAndRawViewsCompileWithFxcToTheOriginalInstructions()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(ViewLoadSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		ProgramMatch match = CompareWithFxc(ViewLoadSource, hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(match.OpcodeDifferences.Keys.Where(k => k.StartsWith("ld_", StringComparison.Ordinal) || k.Contains("atomic", StringComparison.Ordinal)))
				.IsEmpty().Because(hlsl);
		}
	}

	[Test]
	public async Task DoublePrecisionMathCompilesWithFxcToTheOriginalDoubleInstructions()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(DoubleSource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);
		ProgramMatch match = CompareWithFxc(DoubleSource, hlsl);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			// The words of a selected double are moved as two uints instead of with dmov and dmovc, which is the same.
			await Assert.That(match.OpcodeDifferences.Keys.Where(k => k.StartsWith('d') && k is not "div" and not "discard" and not "dp2" and not "dp3" and not "dp4"
				and not "dmov" and not "dmovc"))
				.IsEmpty().Because($"{string.Join(", ", match.OpcodeDifferences)}\n{hlsl}");
			await Assert.That(hlsl).Contains("0.5L");
		}
	}

	[Test]
	public async Task DynamicallyIndexedTexturesBecomeASwitchOverTheirRegisters()
	{
		// Shader Model 5.0 cannot index a resource array dynamically, so each register gets a case.
		byte[] original = DxilRoundTrip.CompileDxil(ResourceArraySource, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.Switch)).IsEqualTo(2);
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.Sample)).IsEqualTo(4);
			await Assert.That(program.Instructions.Count(i => i.InstructionType == UsilInstructionType.LoadResource)).IsEqualTo(4);
			await DxilRoundTrip.AssertCompilesWithFxc(hlsl);
		}
	}

	[Test]
	public async Task SixtyFourBitIntegerMathCompilesWithDxc()
	{
		byte[] original = DxilRoundTrip.CompileDxil(Int64Source, "frag", "ps_6_0");
		UShaderProgram program = DxilRoundTrip.Decompile(original);
		string hlsl = DxilRoundTrip.WriteFragment(program);

		using (Assert.Multiple())
		{
			await Assert.That(program.UnsupportedInstructions).IsEmpty();
			await Assert.That(program.RequiredFeatures).IsEquivalentTo(new string[] { "Int64" });
			await DxilRoundTrip.AssertCompilesWithDxc(hlsl);
		}
	}

	[Test]
	public async Task RasterizerInputsKeepTheOrderOfTheOriginalParameters()
	{
		// DXC does not pack SV_SampleIndex, but FXC packs it with the other rasterizer values in parameter order.
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] original = DxilRoundTrip.CompileDxil(RasterizerInputSource, "frag", "ps_6_0");
		string hlsl = DxilRoundTrip.WriteFragment(DxilRoundTrip.Decompile(original));
		ProgramMatch match = CompareWithFxc(RasterizerInputSource, hlsl);

		await Assert.That(match.InputSignatureMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
	}

	/// <summary>
	/// Compiles the original source and the decompiled source with FXC and compares the programs.
	/// </summary>
	private static ProgramMatch CompareWithFxc(string source, string hlsl)
	{
		DxbcContainer expected = ShaderRoundTrip.Compile(source, "frag", "ps_5_0");
		DxbcContainer actual = ShaderRoundTrip.Compile(hlsl, HlslVariantWriter.FragmentFunctionName, "ps_5_0");
		return ProgramComparer.Compare(expected, actual, new ShaderParameters());
	}

	private static Dictionary<DxilOpCode, int> WaveOperations(byte[] container)
	{
		return DxilRoundTrip.CountOperations(container)
			.Where(p => p.Key is >= DxilOpCode.WaveIsFirstLane and <= DxilOpCode.QuadOp or DxilOpCode.WaveAllBitCount or DxilOpCode.WavePrefixBitCount)
			.ToDictionary(p => p.Key, p => p.Value);
	}
}
