using AssetRipper.Export.Tests.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Compute kernels compiled with DXC: each is decompiled from its DXIL into a <c>.compute</c> source by the compute shader
/// writer, compiled again with DXC and compared with the original DXIL, and compiled with FXC when it needs no Shader
/// Model 6 function.
/// </summary>
internal class DxilComputeRoundTripTests
{
	private const string ReductionSource = """
		StructuredBuffer<float> _Input : register(t0);
		RWStructuredBuffer<float> _Output : register(u0);
		RWStructuredBuffer<int> _Signed : register(u1);
		RWByteAddressBuffer _Raw : register(u2);
		cbuffer Params { uint _Count; };
		groupshared float partial[64];
		groupshared uint counter;
		groupshared int extreme;
		[numthreads(64, 1, 1)]
		void CSReduce(uint3 id : SV_DispatchThreadID, uint3 group : SV_GroupID, uint3 local : SV_GroupThreadID, uint index : SV_GroupIndex)
		{
			partial[index] = id.x < _Count ? _Input[id.x] : 0.0;
			if (index == 0)
			{
				counter = 0;
				extreme = -2147483647;
			}
			GroupMemoryBarrierWithGroupSync();
			[unroll] for (uint stride = 32; stride > 0; stride >>= 1)
			{
				if (index < stride)
				{
					partial[index] += partial[index + stride];
				}
				GroupMemoryBarrierWithGroupSync();
			}
			uint previous;
			InterlockedAdd(counter, 1u, previous);
			InterlockedMax(extreme, (int)local.x - 32);
			uint exchanged;
			InterlockedCompareExchange(counter, 64u, 0u, exchanged);
			GroupMemoryBarrierWithGroupSync();
			if (index == 0)
			{
				_Output[group.x] = partial[0];
				_Signed[group.x] = extreme;
				_Raw.Store4(group.x * 16, uint4(previous, exchanged, counter, asuint(partial[1])));
				_Raw.Store(group.x * 4 + 1024, 7u);
			}
		}
		""";

	private const string StructuredStoreSource = """
		struct Particle { float life; float3 velocity; };
		RWStructuredBuffer<Particle> _Particles : register(u0);
		RWStructuredBuffer<float4> _Colors : register(u1);
		RWStructuredBuffer<uint> _Alive : register(u2);
		[numthreads(8, 8, 1)]
		void CSUpdate(uint3 id : SV_DispatchThreadID)
		{
			uint i = id.y * 64 + id.x;
			_Particles[i].velocity = float3(id.xy, 1.0) * 0.5;
			_Colors[i] = float4(id.x, id.y, 0.0, 1.0);
			if ((i & 3u) == 0u)
			{
				uint slot = _Alive.IncrementCounter();
				_Alive[slot] = i;
			}
		}
		""";

	private const string AppendConsumeSource = """
		AppendStructuredBuffer<float3> _Points : register(u0);
		ConsumeStructuredBuffer<uint> _Free : register(u1);
		RWStructuredBuffer<uint> _Taken : register(u2);
		[numthreads(64, 1, 1)]
		void CSAppend(uint3 id : SV_DispatchThreadID)
		{
			if ((id.x & 1u) == 0u)
			{
				_Points.Append(float3(id.x, 1.0, 2.0));
			}
			else
			{
				uint slot = _Free.Consume();
				_Taken[id.x] = slot;
			}
		}
		""";

	private const string WaveSource = """
		StructuredBuffer<float> _Values : register(t0);
		RWStructuredBuffer<float> _Output : register(u0);
		RWStructuredBuffer<uint> _Counters : register(u1);
		cbuffer Params { uint _Count; };
		groupshared float laneTotals[64];
		[numthreads(64, 1, 1)]
		void CSWave(uint3 id : SV_DispatchThreadID, uint groupIndex : SV_GroupIndex)
		{
			float value = id.x < _Count ? _Values[id.x] : 0.0;
			float total = WaveActiveSum(value);
			laneTotals[groupIndex] = total;
			GroupMemoryBarrierWithGroupSync();
			if (id.x < _Count)
			{
				_Output[id.x] = WavePrefixSum(value) + laneTotals[0] + countbits(WaveActiveBallot(value > 0.5).x);
			}
			if (WaveIsFirstLane())
			{
				InterlockedAdd(_Counters[0], WaveGetLaneCount());
			}
		}
		""";

	[Test]
	public async Task GroupSharedReductionWithAtomicsIsDecompiled()
	{
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip(ReductionSource, "CSReduce", "cs_6_0");
		PassReport kernel = result.Passes.Single();

		using (Assert.Multiple())
		{
			await Assert.That(kernel.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join(" ", kernel.Variants.SelectMany(v => v.Stages).SelectMany(s => s.Reasons)));
			await Assert.That(text).Contains("groupshared uint groupShared0[64];");
			await Assert.That(text).Contains("groupshared int ");
			await Assert.That(text).Contains("InterlockedMax(");
			await Assert.That(text).Contains("InterlockedCompareExchange(");
			await Assert.That(text).Contains("GroupMemoryBarrierWithGroupSync();");
			await Assert.That(text).Contains(".Store4(");
			await Assert.That(text).Contains("[numthreads(64, 1, 1)]");
			await Assert.That(text).DoesNotContain("#pragma use_dxc");
			await AssertSameKernel(match, text, 0.9);
			await Assert.That(match.OpcodeDifferences.ContainsKey("atomicreadmodifywrite")).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
			await Assert.That(match.OpcodeDifferences.ContainsKey("compareexchange")).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
			await Assert.That(match.OpcodeDifferences.ContainsKey(nameof(DxilOpCode.Barrier))).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
			await Assert.That(match.OpcodeDifferences.ContainsKey(nameof(DxilOpCode.BufferStore))).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
		}
	}

	[Test]
	public async Task GroupSharedAtomicsWithComputedIndicesAddressTheElementDirectly()
	{
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip("""
			RWStructuredBuffer<int> _Output : register(u0);
			groupshared int counts[4];
			[numthreads(64, 1, 1)]
			void CSCount(uint index : SV_GroupIndex)
			{
				if (index < 4)
				{
					counts[index] = 100;
				}
				GroupMemoryBarrierWithGroupSync();
				int before;
				InterlockedAdd(counts[index & 3], -3, before);
				int masked;
				InterlockedAnd(counts[(index >> 2) & 3], ~(1 << (index & 31)), masked);
				int toggled;
				InterlockedXor(counts[1], (int)index, toggled);
				GroupMemoryBarrierWithGroupSync();
				_Output[index] = before * 1000 + masked + toggled + counts[index & 3];
			}
			""", "CSCount", "cs_6_0");

		using (Assert.Multiple())
		{
			await Assert.That(result.Passes.Single().Status).IsEqualTo(DecompilationStatus.Ok);
			// The element index is the computed value itself: no copy into another register and no byte offset.
			await Assert.That(text).Matches(@"InterlockedAdd\(groupShared0\[itmp\d+(?:\.[xyzw])?\], 0xFFFFFFFDu, atomic0\);");
			await Assert.That(text).Matches(@"InterlockedAnd\(groupShared0\[itmp\d+(?:\.[xyzw])?\], ");
			await Assert.That(text).Contains("InterlockedXor(groupShared0[1u], ");
			await Assert.That(text).DoesNotContain(">> 2)]");
			await AssertSameKernel(match, text, 0.9);
			await Assert.That(match.OpcodeDifferences.ContainsKey("atomicreadmodifywrite")).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
		}
	}

	[Test]
	public async Task StoresToStructuredElementsAndCountersAreDecompiled()
	{
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip(StructuredStoreSource, "CSUpdate", "cs_6_0");

		using (Assert.Multiple())
		{
			await Assert.That(result.Passes.Single().Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(text).Contains(".IncrementCounter()");
			// The velocity is the second to fourth dword of its element, and a color all four of its element.
			await Assert.That(text).Matches(@"_Uav0\[\w+(?:\.\w)?\]\.data\[1\] = ");
			await Assert.That(text).Matches(@"_Uav0\[\w+(?:\.\w)?\]\.data\[3\] = ");
			await Assert.That(text).Matches(@"_Uav1\[\w+(?:\.\w)?\]\.data\[0\] = ");
			await Assert.That(text).Matches(@"_Uav1\[\w+(?:\.\w)?\]\.data\[3\] = ");
			// Elements are written dword by dword, which DXC compiles to one store per dword instead of one per element.
			await AssertSameKernel(match, text, 0.75);
			await Assert.That(match.OpcodeDifferences.ContainsKey(nameof(DxilOpCode.BufferUpdateCounter))).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
		}
	}

	[Test]
	public async Task AppendAndConsumeBuffersAreDecompiled()
	{
		// DXIL keeps the class names of resources, which tell append and consume buffers apart from views with counters.
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip(AppendConsumeSource, "CSAppend", "cs_6_0");

		using (Assert.Multiple())
		{
			await Assert.That(result.Passes.Single().Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(text).Contains("AppendStructuredBuffer<_Uav0_Element> _Uav0");
			await Assert.That(text).Contains("ConsumeStructuredBuffer<_Uav1_Element> _Uav1");
			await Assert.That(text).Contains("_Uav0.Append(append0);");
			await Assert.That(text).Contains("_Uav1_Element consume0 = _Uav1.Consume();");
			await Assert.That(text).DoesNotContain("IncrementCounter");
			await AssertSameKernel(match, text, 0.75);
			await Assert.That(match.OpcodeDifferences.ContainsKey(nameof(DxilOpCode.BufferUpdateCounter))).IsFalse().Because(string.Join(", ", match.OpcodeDifferences));
		}
	}

	[Test]
	public async Task RawBufferStoresOfShaderModel62AreDecompiled()
	{
		// From Shader Model 6.2, DXC writes raw and structured stores as rawBufferStore.
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip(StructuredStoreSource, "CSUpdate", "cs_6_2");

		using (Assert.Multiple())
		{
			await Assert.That(result.Passes.Single().Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(text).Matches(@"_Uav0\[\w+(?:\.\w)?\]\.data\[1\] = ");
			await AssertSameKernel(match, text, 0.75);
			await Assert.That(match.RecompiledInstructionCount).IsGreaterThan(0);
		}
	}

	[Test]
	public async Task WaveKernelIsWrittenForDxcWithItsFeatures()
	{
		(string text, ShaderDecompilationResult result, ProgramMatch match) = RunRoundTrip(WaveSource, "CSWave", "cs_6_0");
		StageReport stage = result.Passes.Single().Variants.Single().Stages.Single();

		using (Assert.Multiple())
		{
			await Assert.That(stage.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(stage.Profile).IsEqualTo("cs_6_0");
			await Assert.That(text).Contains("#pragma use_dxc");
			await Assert.That(text).Contains("#pragma require WaveBallot WaveBasic WaveMath");
			await Assert.That(text).Contains("WavePrefixSum(");
			await AssertSameKernel(match, text, 0.9);
		}
	}

	[Test]
	public async Task DirectXBackendPassesDxilKernelsToTheDxilBackend()
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		byte[] code = DxilRoundTrip.CompileDxil(StructuredStoreSource, "CSUpdate", "cs_6_0");
		ComputeKernelProgram program = new(code, new ShaderParameters(), [ShaderKeywordSet.Empty], []);
		ComputeKernelSource kernel = new(0, "CSUpdate", [program], new HashSet<string>(StringComparer.Ordinal), []);

		ComputeConvertedKernel converted = new DirectXComputeKernelBackend().Convert(kernel, program);

		await Assert.That(converted).IsTypeOf<UsilComputeKernel>();
		UsilComputeKernel usil = (UsilComputeKernel)converted;
		using (Assert.Multiple())
		{
			await Assert.That(usil.Profile).IsEqualTo("cs_5_0");
			await Assert.That(usil.OriginalContainer).IsEquivalentTo(code);
			await Assert.That(usil.Program.ThreadGroupSize).IsEquivalentTo(new[] { 8, 8, 1 });
			await Assert.That(usil.Program.UnsupportedInstructions).IsEmpty();
		}
	}

	/// <summary>
	/// Compiles one kernel with DXC, writes it as a compute shader, compiles that again with DXC for the same profile (and
	/// with FXC for cs_5_0 when the kernel needs no Shader Model 6 function) and compares the DXIL with the original.
	/// </summary>
	private static (string Text, ShaderDecompilationResult Result, ProgramMatch Match) RunRoundTrip(string source, string kernelName, string profile)
	{
		Skip.Unless(DxcCompiler.IsAvailable, DxcCompiler.Requirement);
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		byte[] code = DxilRoundTrip.CompileDxil(source, kernelName, profile);
		ComputeKernelProgram program = new(code, new ShaderParameters(), [ShaderKeywordSet.Empty], []);
		ComputeKernelSource kernel = new(0, kernelName, [program], new HashSet<string>(StringComparer.Ordinal), []);
		(string text, ShaderDecompilationResult result) = ComputeRoundTrip.Decompile([kernel]);
		string macro = ComputeShaderWriter.GetKernelMacro(kernel);

		DxcCompiler.Result recompiled = DxcCompiler.Compile(text, kernelName, profile, "-D", $"{macro}=1");
		if (!recompiled.Success)
		{
			throw new InvalidOperationException($"DXC failed to compile the decompiled kernel:\n{recompiled.Messages}\n{text}");
		}
		if (!text.Contains("#pragma use_dxc", StringComparison.Ordinal))
		{
			D3DCompileResult fxc = D3DShaderCompiler.Compile(text, kernelName, "cs_5_0", [macro]);
			if (!fxc.Success)
			{
				throw new InvalidOperationException($"FXC failed to compile the decompiled kernel:\n{fxc.Messages}\n{text}");
			}
		}
		ProgramMatch match = DxilProgramComparer.Compare(code, recompiled.Program, new ShaderParameters())
			?? throw new InvalidOperationException("The recompiled kernel could not be compared.");
		return (text, result, match);
	}

	private static async Task AssertSameKernel(ProgramMatch match, string text, double minimumSimilarity)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{text}");
		await Assert.That(match.OpcodeSimilarity).IsGreaterThanOrEqualTo(minimumSimilarity).Because($"{string.Join(", ", match.OpcodeDifferences)}\n{text}");
	}
}
