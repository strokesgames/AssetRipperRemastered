using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for translating the Metal kernels of compute shaders, with threadgroup memory, barriers, atomics and counters.
/// </summary>
internal class MetalKernelTests
{
	/// <summary>
	/// A parallel sum over a group in threadgroup memory.
	/// </summary>
	private const string ReduceSource = """
		struct Particle { float3 position; float3 velocity; uint flags; };
		StructuredBuffer<Particle> _Particles;
		RWStructuredBuffer<float> _Sums;
		uint _Count;
		groupshared float sharedSums[64];
		[numthreads(64, 1, 1)]
		void CSReduce(uint3 groupId : SV_GroupID, uint groupIndex : SV_GroupIndex, uint3 dispatchId : SV_DispatchThreadID)
		{
			float value = dispatchId.x < _Count ? length(_Particles[dispatchId.x].velocity) : 0.0;
			sharedSums[groupIndex] = value;
			GroupMemoryBarrierWithGroupSync();
			[unroll]
			for (uint stride = 32; stride > 0; stride >>= 1)
			{
				if (groupIndex < stride)
				{
					sharedSums[groupIndex] += sharedSums[groupIndex + stride];
				}
				GroupMemoryBarrierWithGroupSync();
			}
			if (groupIndex == 0)
			{
				_Sums[groupId.x] = sharedSums[0];
			}
		}
		""";

	/// <summary>
	/// What HLSLcc writes for <see cref="ReduceSource"/>, shortened to the first two steps of the sum.
	/// </summary>
	private const string ReduceHlslcc = MetalTranslation.Header + """
		struct Globals_Type
		{
		    uint _Count;
		};
		struct _Particles_Type
		{
		    uint value[7];
		};
		struct _Sums_Type
		{
		    uint value[1];
		};
		struct TGSM0_Type
		{
		    uint value[1];
		};
		kernel void computeMain(
		    constant Globals_Type& Globals [[ buffer(1) ]],
		    const device _Particles_Type *_Particles [[ buffer(2) ]],
		    device _Sums_Type *_Sums [[ buffer(0) ]],
		    uint mtl_ThreadIndexInThreadGroup [[ thread_index_in_threadgroup ]],
		    uint3 mtl_ThreadGroupID [[ threadgroup_position_in_grid ]],
		    uint3 mtl_ThreadID [[ thread_position_in_grid ]])
		{
		    float u_xlat0;
		    int u_xlati0;
		    bool2 u_xlatb0;
		    bool4 u_xlatb1;
		    float3 u_xlat2;
		    int u_xlati2;
		    threadgroup TGSM0_Type TGSM0[64];
		    u_xlatb0.x = mtl_ThreadID.x<Globals._Count;
		    u_xlat2.xyz = float3(as_type<float>(_Particles[mtl_ThreadID.x].value[(0xc >> 2) + 0]), as_type<float>(_Particles[mtl_ThreadID.x].value[(0xc >> 2) + 1]), as_type<float>(_Particles[mtl_ThreadID.x].value[(0xc >> 2) + 2]));
		    u_xlat2.x = dot(u_xlat2.xyz, u_xlat2.xyz);
		    u_xlat2.x = sqrt(u_xlat2.x);
		    u_xlat0 = u_xlatb0.x ? u_xlat2.x : float(0.0);
		    TGSM0[mtl_ThreadIndexInThreadGroup].value[(0x0 >> 2)] = as_type<uint>(u_xlat0);
		    threadgroup_barrier(mem_flags::mem_threadgroup);
		    u_xlatb1 = (uint4(mtl_ThreadIndexInThreadGroup, mtl_ThreadIndexInThreadGroup, mtl_ThreadIndexInThreadGroup, mtl_ThreadIndexInThreadGroup)<uint4(0x20u, 0x10u, 0x8u, 0x4u));
		    if(u_xlatb1.x){
		        u_xlati2 = int(mtl_ThreadIndexInThreadGroup) + 0x20;
		        u_xlat2.x = as_type<float>(TGSM0[u_xlati2].value[(0x0 >> 2) + 0]);
		        u_xlat0 = u_xlat2.x + u_xlat0;
		        TGSM0[mtl_ThreadIndexInThreadGroup].value[(0x0 >> 2)] = as_type<uint>(u_xlat0);
		    }
		    threadgroup_barrier(mem_flags::mem_threadgroup);
		    if((mtl_ThreadIndexInThreadGroup)==uint(0)){
		        u_xlati0 = int(TGSM0[0x0].value[(0x0 >> 2) + 0]);
		        _Sums[mtl_ThreadGroupID.x].value[(0x0 >> 2)] = uint(u_xlati0);
		    }
		    return;
		}
		""";

	private static string Kernel(string source, string name, params int[] size)
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(source), UnityMetalKernel.EntryPoint, null);
		return string.Join("\n", MetalKernelWriter.Write(translation, name, size)) + "\n";
	}

	[Test]
	public async Task ThreadgroupMemoryBecomesGroupSharedAndBarriersSynchronizeTheGroup()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(ReduceHlslcc), UnityMetalKernel.EntryPoint, null);
		string hlsl = string.Join("\n", MetalKernelWriter.Write(translation, "CSReduce", [64, 1, 1]));

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("groupshared TGSM0_Type TGSM0[64];");
			await Assert.That(hlsl).Contains("[numthreads(64, 1, 1)]\nvoid CSReduce(uint mtl_ThreadIndexInThreadGroup : SV_GroupIndex, uint3 mtl_ThreadGroupID : SV_GroupID, uint3 mtl_ThreadID : SV_DispatchThreadID)");
			await Assert.That(hlsl).Contains("\tGroupMemoryBarrierWithGroupSync();");
			await Assert.That(hlsl).Contains("RWStructuredBuffer<_Sums_Type> _Sums : register(u0);");
			await Assert.That(hlsl).Contains("StructuredBuffer<_Particles_Type> _Particles;");
		}
	}

	[Test]
	public async Task ReduceKernelCompilesLikeTheSource()
	{
		DxbcContainer original = ShaderRoundTrip.Compile(ReduceSource, "CSReduce", "cs_5_0");
		DxbcContainer recompiled = ShaderRoundTrip.Compile(Kernel(ReduceHlslcc, "CSReduce", 64, 1, 1), "CSReduce", "cs_5_0");

		ProgramMatch match = ProgramComparer.Compare(original, recompiled, ShaderRoundTrip.CreateParameters(original));
		string[] opcodes = [.. recompiled.Program.Instructions.Select(i => i.Opcode.ToString())];

		using (Assert.Multiple())
		{
			await Assert.That(match.BindingsMatched).IsEqualTo(match.Bindings).Because(string.Join("; ", match.Mismatches));
			await Assert.That(opcodes).Contains(nameof(Opcode.sync));
			await Assert.That(opcodes).Contains(nameof(Opcode.store_structured));
			await Assert.That(opcodes).Contains(nameof(Opcode.ld_structured));
		}
	}

	[Test]
	public async Task HistogramAtomicsAndEarlyReturnsCompile()
	{
		string hlsl = Kernel(MetalTranslation.Header + """
			struct Globals_Type
			{
			    uint _Count;
			};
			struct _Particles_Type
			{
			    uint value[7];
			};
			struct _Histogram_Type
			{
			    uint value[1];
			};
			kernel void computeMain(
			    constant Globals_Type& Globals [[ buffer(1) ]],
			    const device _Particles_Type *_Particles [[ buffer(2) ]],
			    device _Histogram_Type *_Histogram [[ buffer(0) ]],
			    uint3 mtl_ThreadID [[ thread_position_in_grid ]])
			{
			    float u_xlat0;
			    bool u_xlatb0;
			    uint2 u_xlatu1;
			    uint u_xlatu2;
			    u_xlatb0 = mtl_ThreadID.x>=Globals._Count;
			    if(u_xlatb0){
			        return;
			    }
			    u_xlat0 = as_type<float>(_Particles[mtl_ThreadID.x].value[(0x4 >> 2) + 0]);
			    u_xlatu2 = _Particles[mtl_ThreadID.x].value[(0x18 >> 2) + 0];
			    u_xlat0 = clamp(fma(u_xlat0, 0.5, 0.5), 0.0f, 1.0f) * 15.0;
			    u_xlatu1.x = uint(u_xlat0);
			    u_xlatu1.y = 0x0u;
			    u_xlatu1.x = uint(atomic_fetch_add_explicit(reinterpret_cast<device atomic_uint *>(&_Histogram[u_xlatu1.x].value[u_xlatu1.y >> 2u]), 0x1, memory_order::memory_order_relaxed));
			    atomic_fetch_max_explicit(reinterpret_cast<device atomic_uint *>(&_Histogram[int(0x10)].value[int(0x0) >> 2]), u_xlatu1.x, memory_order::memory_order_relaxed);
			    atomic_fetch_min_explicit(reinterpret_cast<device atomic_uint *>(&_Histogram[int(0x11)].value[int(0x0) >> 2]), u_xlatu2, memory_order::memory_order_relaxed);
			    atomic_fetch_or_explicit(reinterpret_cast<device atomic_uint *>(&_Histogram[int(0x12)].value[int(0x0) >> 2]), u_xlatu2, memory_order::memory_order_relaxed);
			    {
			        uint compare_value = 0x0u;
			        atomic_compare_exchange_weak_explicit(reinterpret_cast<device atomic_uint *>(&_Histogram[int(0x13)].value[int(0x0) >> 2]), &compare_value, mtl_ThreadID.x, memory_order::memory_order_relaxed, memory_order::memory_order_relaxed);
			    }
			    return;
			}
			""", "CSHistogram", 64, 1, 1);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "CSHistogram", "cs_5_0");
		// The exchange's previous value is unused, so the compiler stores without returning it, as it does for the source.
		Opcode[] atomics = [Opcode.imm_atomic_iadd, Opcode.atomic_umax, Opcode.atomic_umin, Opcode.atomic_or, Opcode.atomic_cmp_store];

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("uint mtl_atomic0;\n\tInterlockedAdd(_Histogram[u_xlatu1.x].value[u_xlatu1.y >> 2u], 0x1, mtl_atomic0);\n\tu_xlatu1.x = uint(mtl_atomic0);");
			await Assert.That(hlsl).Contains("InterlockedCompareExchange(_Histogram[int(0x13)].value[int(0x0) >> 2], compare_value, mtl_ThreadID.x, compare_value);");
			await Assert.That(atomics.Where(a => !program.Program.Instructions.Any(i => i.Opcode == a))).IsEmpty();
		}
	}

	[Test]
	public async Task AppendCountersBecomeIncrementCounter()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(MetalTranslation.Header + """
			struct _Alive_Type
			{
			    uint value[4];
			};
			kernel void computeMain(
			    device _Alive_Type *_Alive [[ buffer(0) ]],
			    uint3 mtl_ThreadID [[ thread_position_in_grid ]],
					device atomic_uint* _Alive_counter [[ buffer(3) ]])
			{
			    uint u_xlatu2;
			    u_xlatu2 = atomic_fetch_add_explicit(_Alive_counter, 1, memory_order::memory_order_relaxed);
			    _Alive[u_xlatu2].value[(0x0 >> 2)] = mtl_ThreadID.x;
			    return;
			}
			"""), UnityMetalKernel.EntryPoint, null);
		string hlsl = string.Join("\n", MetalKernelWriter.Write(translation, "CSAppend", [32]));

		ShaderRoundTrip.Compile(hlsl, "CSAppend", "cs_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("u_xlatu2 = _Alive.IncrementCounter();");
			await Assert.That(hlsl).Contains("[numthreads(32, 1, 1)]");
		}
	}

	[Test]
	public async Task RawBuffersAndDeviceBarriersCompile()
	{
		string hlsl = Kernel(MetalTranslation.Header + """
			kernel void computeMain(
			    device uint *_Raw [[ buffer(0) ]],
			    uint3 mtl_ThreadIDInGroup [[ thread_position_in_threadgroup ]],
			    uint3 mtl_ThreadID [[ thread_position_in_grid ]],
			    uint3 mtl_GroupSize [[ threads_per_threadgroup ]])
			{
			    float u_xlat0;
			    uint4 u_xlatu0;
			    int u_xlati1;
			    u_xlati1 = int(mtl_ThreadID.x) << 0x4;
			    u_xlatu0 = uint4(_Raw[(u_xlati1 >> 2) + 0], _Raw[(u_xlati1 >> 2) + 1], _Raw[(u_xlati1 >> 2) + 2], mtl_ThreadIDInGroup.x + mtl_GroupSize.x);
			    _Raw[(u_xlati1 >> 2)] = u_xlatu0.w;
			    u_xlatu0.x = uint(atomic_fetch_add_explicit(reinterpret_cast<device atomic_int *>(&_Raw[0x0 >> 2]), 0x1, memory_order::memory_order_relaxed));
			    #if __HAVE_SIMDGROUP_BARRIER__
			    simdgroup_barrier(mem_flags::mem_device | mem_flags::mem_texture);
			    #else
			    threadgroup_barrier(mem_flags::mem_device | mem_flags::mem_texture);
			    #endif
			    u_xlat0 = float(u_xlatu0.x) * 0.5;
			    _Raw[(u_xlati1 >> 2) + 1] = as_type<uint>(u_xlat0);
			    return;
			}
			""", "CSByteAddress", 16, 1, 1);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "CSByteAddress", "cs_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("RWByteAddressBuffer _Raw : register(u0);");
			await Assert.That(hlsl).Contains("_Raw.InterlockedAdd((0x0 >> 2) * 4, 0x1, mtl_atomic0);");
			await Assert.That(hlsl).Contains("\tDeviceMemoryBarrierWithGroupSync();");
			await Assert.That(hlsl).Contains("static const uint3 mtl_ThreadGroupSize = uint3(16, 1, 1);");
			await Assert.That(hlsl).Contains("uint3 mtl_GroupSize = (uint3)mtl_ThreadGroupSize;");
			await Assert.That(program.Program.Instructions.Any(i => i.Opcode == Opcode.store_raw)).IsTrue();
		}
	}

	[Test]
	public async Task KernelSamplesReadAnExplicitLevel()
	{
		string hlsl = Kernel(MetalTranslation.Header + """
			struct Globals_Type
			{
			    float4 _Tint;
			};
			kernel void computeMain(
			    constant Globals_Type& Globals [[ buffer(0) ]],
			    texture2d<float, access::sample > _Input [[ texture(1) ]] ,
			    texture3d<float, access::write > _Volume [[ texture(0) ]] ,
			    uint3 mtl_ThreadID [[ thread_position_in_grid ]])
			{
			    constexpr sampler sampler_linear_clamp(filter::linear,mip_filter::nearest,address::clamp_to_edge);
			    float4 u_xlat0;
			    u_xlat0.xyz = (float3(mtl_ThreadID.xyz) + float3(0.5, 0.5, 0.5)) * float3(0.0625, 0.0625, 0.0625);
			    u_xlat0.xyw = _Input.sample(sampler_linear_clamp, u_xlat0.xy).xyz;
			    u_xlat0.w = float(_Input.get_width(0x0) ^ _Input.get_height(0x0));
			    _Volume.write(u_xlat0 * Globals._Tint, mtl_ThreadID.xyz);
			    return;
			}
			""", "CSVolume", 4, 4, 4);

		ShaderRoundTrip.Compile(hlsl, "CSVolume", "cs_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(hlsl).Contains("_Input.SampleLevel(sampler_linear_clamp, u_xlat0.xy, 0)");
			await Assert.That(hlsl).Contains("RWTexture3D<float4> _Volume : register(u0);");
			await Assert.That(hlsl).Contains("_Volume[mtl_ThreadID.xyz] = u_xlat0 * _Tint;");
			await Assert.That(hlsl).Contains("[numthreads(4, 4, 4)]");
		}
	}

	[Test]
	public async Task KernelCodeHeaderGivesTheThreadGroupSize()
	{
		List<byte> code = [];
		code.AddRange(BitConverter.GetBytes(UnityMetalKernel.Magic));
		code.AddRange(BitConverter.GetBytes(2));
		code.AddRange(BitConverter.GetBytes(20));
		code.AddRange(BitConverter.GetBytes((ushort)8));
		code.AddRange(BitConverter.GetBytes((ushort)4));
		code.AddRange(BitConverter.GetBytes((ushort)2));
		code.AddRange(BitConverter.GetBytes((ushort)1));
		code.AddRange(Encoding.UTF8.GetBytes(MetalTranslation.Header + "kernel void computeMain(uint3 id [[ thread_position_in_grid ]])\n{\n}\n"));
		code.Add(0);

		(List<string> lines, MetalStageTranslation translation) = MetalKernelWriter.Decompile([.. code], "Main", null, null);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(lines).Contains("[numthreads(8, 4, 2)]");
			await Assert.That(lines).Contains("void Main(uint3 id : SV_DispatchThreadID)");
		}
	}

	[Test]
	public async Task GridSizesAreReported()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(MetalTranslation.Header + """
			kernel void computeMain(uint3 groups [[ threadgroups_per_grid ]], uint3 id [[ thread_position_in_grid ]])
			{
			}
			"""), UnityMetalKernel.EntryPoint, null);

		await Assert.That(translation.Unsupported).Contains("entry parameter uint3 groups [[threadgroups_per_grid]]");
	}

	[Test]
	public async Task UntranslatedKernelConstructsAreMarkedAsErrors()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(MetalTranslation.Header + """
			kernel void computeMain(device uint *_Raw [[ buffer(0) ]], uint3 mtl_Grid [[ threads_per_grid ]], uint3 mtl_ThreadID [[ thread_position_in_grid ]])
			{
			    _Raw[mtl_ThreadID.x] = mtl_Grid.x;
			    return;
			}
			"""), UnityMetalKernel.EntryPoint, null);
		List<string> lines = MetalKernelWriter.Write(translation, "CSGrid", [64]);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).Contains("entry parameter uint3 mtl_Grid [[threads_per_grid]]");
			await Assert.That(lines[0]).IsEqualTo("// ERROR: the kernel's entry parameter uint3 mtl_Grid [[threads_per_grid]] is not translated.");
			await Assert.That(lines.Count(l => l.StartsWith("// ERROR:", StringComparison.Ordinal))).IsEqualTo(translation.Unsupported.Count);
		}
	}

	[Test]
	public async Task TranslatedKernelsHaveNoErrorLines()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(ReduceHlslcc), UnityMetalKernel.EntryPoint, null);
		List<string> lines = MetalKernelWriter.Write(translation, "CSReduce", [64, 1, 1]);

		await Assert.That(lines.Any(l => l.Contains("ERROR", StringComparison.Ordinal))).IsFalse();
	}
}
