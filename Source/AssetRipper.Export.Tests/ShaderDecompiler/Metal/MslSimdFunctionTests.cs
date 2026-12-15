using AssetRipper.IO.Files;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.ShaderLab;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for SIMD-group and quad-group functions, which become HLSL wave and quad intrinsics compiled with DXC.
/// </summary>
internal class MslSimdFunctionTests
{
	/// <summary>
	/// A SPIRV-Cross fragment function with the subgroup helpers it writes for wave intrinsics.
	/// </summary>
	private const string WaveFragment = """
		#include <metal_stdlib>
		#include <simd/simd.h>
		using namespace metal;
		template<typename T>
		inline T spvSubgroupBroadcast(T value, ushort lane)
		{
		    return simd_broadcast(value, lane);
		}
		template<>
		inline bool spvSubgroupBroadcast(bool value, ushort lane)
		{
		    return !!simd_broadcast((ushort)value, lane);
		}
		inline uint4 spvSubgroupBallot(bool value)
		{
		    simd_vote vote = simd_ballot(value);
		    return uint4(as_type<uint2>((simd_vote::vote_t)vote), 0, 0);
		}
		inline uint spvSubgroupBallotBitCount(uint4 ballot)
		{
		    return popcount(ballot.x) + popcount(ballot.y) + popcount(ballot.z) + popcount(ballot.w);
		}
		inline uint spvSubgroupBallotExclusiveBitCount(uint4 ballot, uint gl_SubgroupInvocationID)
		{
		    uint4 mask = uint4(extract_bits(0xFFFFFFFF, 0, min(gl_SubgroupInvocationID, 32u)), extract_bits(0xFFFFFFFF, 0, (uint)max((int)gl_SubgroupInvocationID - 32, 0)), uint2(0));
		    return spvSubgroupBallotBitCount(ballot & mask);
		}
		template<typename T>
		inline T spvQuadSwap(T value, uint dir)
		{
		    return quad_shuffle_xor(value, dir + 1);
		}
		struct xlatMtlMain_out
		{
		    float4 out_var_SV_Target [[color(0)]];
		};
		struct xlatMtlMain_in
		{
		    float2 in_var_TEXCOORD0 [[user(locn0)]];
		};
		fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]], uint gl_SubgroupInvocationID [[thread_index_in_simdgroup]], uint gl_SubgroupSize [[threads_per_simdgroup]])
		{
		    xlatMtlMain_out out = {};
		    float _40 = in.in_var_TEXCOORD0.x;
		    float _45 = simd_sum(_40) / float(spvSubgroupBallotBitCount(spvSubgroupBallot(true)));
		    float _47 = simd_max(_40);
		    uint _50 = simd_or(as_type<uint>(_40) >> 20u);
		    uint _53 = spvSubgroupBallotExclusiveBitCount(spvSubgroupBallot(_40 > 0.5), gl_SubgroupInvocationID);
		    float _58 = spvSubgroupBroadcast(_40, (gl_SubgroupInvocationID + 1u) % gl_SubgroupSize);
		    float _60 = spvQuadSwap(_40, 0u) + spvQuadSwap(_40, 1u) + quad_shuffle_xor(_40, 3u);
		    out.out_var_SV_Target = float4(_45 + _47 + _58 + _60, float(_50 & 1u), float(_53 & 1u), 1.0);
		    return out;
		}
		""";

	/// <summary>
	/// A fragment function with the SIMD-group functions SPIRV-Cross does not wrap, a quad shuffle by a value only known at
	/// run time, and the lane in the quad as an input.
	/// </summary>
	private const string ShuffleFragment = """
		#include <metal_stdlib>
		#include <simd/simd.h>
		using namespace metal;
		struct xlatMtlMain_out
		{
		    float4 out_var_SV_Target [[color(0)]];
		};
		struct xlatMtlMain_in
		{
		    float2 in_var_TEXCOORD0 [[user(locn0)]];
		};
		fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]], uint mtl_QuadLane [[thread_index_in_quadgroup]])
		{
		    xlatMtlMain_out out = {};
		    float _40 = in.in_var_TEXCOORD0.x;
		    float _41 = simd_shuffle_xor(_40, 2u);
		    float _42 = simd_prefix_inclusive_sum(_40);
		    float _43 = simd_prefix_inclusive_product(_40 + 1.0);
		    uint _44 = uint(in.in_var_TEXCOORD0.y * 3.0);
		    float _45 = quad_shuffle_xor(_40, _44);
		    out.out_var_SV_Target = float4(_41 + _42, _43, _45, float(mtl_QuadLane));
		    return out;
		}
		""";

	[Test]
	public async Task SubgroupFunctionsBecomeWaveIntrinsics()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(WaveFragment, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(translation.RequiresWaveOperations).IsTrue();
			await Assert.That(hlsl).Contains("uint gl_SubgroupInvocationID = WaveGetLaneIndex();");
			await Assert.That(hlsl).Contains("uint gl_SubgroupSize = WaveGetLaneCount();");
			await Assert.That(hlsl).Contains("float _45 = WaveActiveSum(_40) / float(WaveActiveCountBits(true));");
			await Assert.That(hlsl).Contains("float _47 = WaveActiveMax(_40);");
			await Assert.That(hlsl).Contains("uint _50 = WaveActiveBitOr(asuint(_40) >> 20u);");
			await Assert.That(hlsl).Contains("uint _53 = WavePrefixCountBits(_40 > 0.5);");
			await Assert.That(hlsl).Contains("float _58 = WaveReadLaneAt(_40, (gl_SubgroupInvocationID + 1u) % gl_SubgroupSize);");
			await Assert.That(hlsl).Contains("float _60 = QuadReadAcrossX(_40) + QuadReadAcrossY(_40) + QuadReadAcrossDiagonal(_40);");
			await Assert.That(hlsl).DoesNotContain("simd_vote");
		}
	}

	[Test]
	public async Task ShufflesAndInclusivePrefixesBecomeWaveIntrinsics()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(ShuffleFragment, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(translation.RequiresWaveOperations).IsTrue();
			await Assert.That(hlsl).Contains("uint mtl_QuadLane = (WaveGetLaneIndex() & 3u);");
			await Assert.That(hlsl).Contains("float _41 = WaveReadLaneAt(_40, WaveGetLaneIndex() ^ 2u);");
			await Assert.That(hlsl).Contains("float _42 = WavePrefixSum(_40) + _40;");
			await Assert.That(hlsl).Contains("float _43 = WavePrefixProduct(_40 + 1.0) * (_40 + 1.0);");
		}
	}

	[Test]
	public async Task QuadShufflesByRunTimeMasksReadTheLaneOfTheMask()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(ShuffleFragment, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("float _45 = QuadReadLaneAt(_40, (WaveGetLaneIndex() ^ _44) & 3);");
		}
	}

	[Test]
	[Arguments(nameof(WaveFragment))]
	[Arguments(nameof(ShuffleFragment))]
	public async Task WaveAndQuadOutputCompilesWithDxc(string fragment)
	{
		string source = fragment == nameof(WaveFragment) ? WaveFragment : ShuffleFragment;
		string hlsl = MetalTranslation.Write(null, MetalTranslation.Translate(source, ShaderType.Fragment));

		DxcTestCompiler.Result result = DxcTestCompiler.Compile(hlsl, "frag", "ps_6_0");

		await Assert.That(result.Success).IsTrue().Because(result.Messages);
	}

	[Test]
	public async Task PassesWithWaveIntrinsicsAreCompiledWithDxc()
	{
		IShader shader = MetalTestShaders.CreateShader(BuildTarget.StandaloneOSXUniversal,
		[
			(ShaderType.Vertex, MetalTestShaders.PassThroughVertex, []),
			(ShaderType.Fragment, MetalTestShaders.Fragment(string.Empty, "    output.SV_Target0 = float4(simd_sum(input.TEXCOORD0.x));"), []),
		]);
		ISerializedShader parsedForm = shader.ParsedForm!;
		MetalPassProgramWriter writer = new(parsedForm, parsedForm.SubShaders[0].Passes[0], ShaderPlatformBlob.Decompress(shader, 0), MetalTestShaders.Unity2022, BuildTarget.StandaloneOSXUniversal, new ShaderDecompilerOptions());
		PassReport pass = new(0, 0, "Pass", string.Empty);

		writer.Write(new IndentedTextBuilder(), pass);

		using (Assert.Multiple())
		{
			await Assert.That(pass.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(pass.Target).IsEqualTo("5.0");
			await Assert.That(pass.HlslProgram).Contains("#pragma use_dxc\n");
			await Assert.That(pass.HlslProgram).Contains("#pragma require WaveBasic WaveVote WaveBallot WaveMath QuadShuffle\n");
			// OpenGL cannot run wave operations, as for DXIL passes with them.
			await Assert.That(pass.HlslProgram).Contains("#pragma exclude_renderers gles3 glcore\n");
			await Assert.That(pass.HlslProgram).Contains("output.SV_Target0 = (float4)WaveActiveSum(input.TEXCOORD0.x);");
		}
	}
}
