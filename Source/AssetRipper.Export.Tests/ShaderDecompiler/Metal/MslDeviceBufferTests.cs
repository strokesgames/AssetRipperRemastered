using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for device buffers, read-write textures and atomic functions in fragment programs, as HLSLcc and SPIRV-Cross write them.
/// </summary>
internal class MslDeviceBufferTests
{
	/// <summary>
	/// A pixel shader with random write targets: a counter buffer updated with atomics and a texture written every 8 pixels.
	/// </summary>
	private const string RandomWriteSource = """
		cbuffer UnityPerMaterial { float4 _BaseColor; };
		RWStructuredBuffer<uint> _PixelCounters : register(u1);
		RWTexture2D<float4> _PixelLog : register(u2);
		struct v2f { float4 position : SV_POSITION; float2 TEXCOORD0 : TEXCOORD0; };
		[earlydepthstencil]
		float4 frag(v2f input) : SV_Target
		{
			uint2 pixel = (uint2)input.position.xy;
			uint previous;
			InterlockedAdd(_PixelCounters[0], 1u, previous);
			InterlockedMax(_PixelCounters[1], pixel.x + pixel.y * 4096u);
			if ((pixel.x & 7u) == 0u && (pixel.y & 7u) == 0u)
			{
				_PixelLog[pixel >> 3] = float4(input.TEXCOORD0, (float)(previous & 1023u) / 1023.0, 1.0);
			}
			return float4(_BaseColor.rgb * (0.5 + 0.5 * input.TEXCOORD0.x), 1.0);
		}
		""";

	/// <summary>
	/// What HLSLcc writes for <see cref="RandomWriteSource"/>.
	/// </summary>
	private const string RandomWriteHlslcc = MetalTranslation.Header + """
		constant uint32_t rp_output_remap_mask [[ function_constant(1) ]];
		constant const uint rp_output_remap_0 = (rp_output_remap_mask >> 0) & 0xF;
		struct UnityPerMaterial_Type
		{
		    float4 _BaseColor;
		};
		struct _PixelCounters_Type
		{
		    uint value[1];
		};
		struct Mtl_FragmentIn
		{
		    float2 TEXCOORD0 [[ user(TEXCOORD0) ]] ;
		};
		struct Mtl_FragmentOut
		{
		    float4 SV_Target0 [[ color(rp_output_remap_0) ]];
		};
		[[early_fragment_tests]]
		fragment Mtl_FragmentOut xlatMtlMain(
		    constant UnityPerMaterial_Type& UnityPerMaterial [[ buffer(0) ]],
		    device _PixelCounters_Type *_PixelCounters [[ buffer(1) ]],
		    texture2d<float, access::write > _PixelLog [[ texture(2) ]] ,
		    float4 mtl_FragCoord [[ position ]],
		    Mtl_FragmentIn input [[ stage_in ]])
		{
		    Mtl_FragmentOut output;
		    float4 hlslcc_FragCoord = float4(mtl_FragCoord.xyz, 1.0/mtl_FragCoord.w);
		    float u_xlat0;
		    uint4 u_xlatu0;
		    float4 u_xlat1;
		    int u_xlati1;
		    uint u_xlatu1;
		    int2 u_xlati3;
		    uint u_xlatu3;
		    bool2 u_xlatb3;
		    u_xlatu0 = uint4(hlslcc_FragCoord.xyyy);
		    u_xlati1 = atomic_fetch_add_explicit(reinterpret_cast<device atomic_int *>(&_PixelCounters[int(0x0)].value[int(0x0) >> 2]), 0x1, memory_order::memory_order_relaxed);
		    u_xlati3.x = int(u_xlatu0.w) << 0xc;
		    u_xlatu3 = u_xlatu0.x + uint(u_xlati3.x);
		    atomic_fetch_max_explicit(reinterpret_cast<device atomic_uint *>(&_PixelCounters[int(0x1)].value[int(0x0) >> 2]), u_xlatu3, memory_order::memory_order_relaxed);
		    u_xlati3.xy = int2(u_xlatu0.xw & uint2(0x7u, 0x7u));
		    u_xlatb3.xy = (u_xlati3.xy==int2(0x0, 0x0));
		    u_xlatb3.x = u_xlatb3.y && u_xlatb3.x;
		    if(u_xlatb3.x){
		        u_xlatu0 = u_xlatu0 >> uint4(0x3u, 0x3u, 0x3u, 0x3u);
		        u_xlatu1 = uint(u_xlati1) & 0x3ffu;
		        u_xlat1.x = float(u_xlatu1);
		        u_xlat1.z = u_xlat1.x * 0.000977517106;
		        u_xlat1.xy = input.TEXCOORD0.xy;
		        u_xlat1.w = 1.0;
		        _PixelLog.write(u_xlat1, u_xlatu0.xy);
		    }
		    u_xlat0 = fma(input.TEXCOORD0.x, 0.5, 0.5);
		    output.SV_Target0.xyz = float3(u_xlat0) * UnityPerMaterial._BaseColor.xyz;
		    output.SV_Target0.w = 1.0;
		    return output;
		}
		""";

	/// <summary>
	/// A SPIRV-Cross fragment function with a structured buffer, a raw buffer and a read-write texture.
	/// </summary>
	internal static string SpirvCrossFragment(string declarations, string parameters, string body)
	{
		return """
			#pragma clang diagnostic ignored "-Wunused-variable"
			#include <metal_stdlib>
			#include <simd/simd.h>
			#include <metal_atomic>
			using namespace metal;
			""" + "\n" + declarations + "\n" + $$"""
			struct xlatMtlMain_out
			{
			    float4 out_var_SV_Target [[color(0)]];
			};
			struct xlatMtlMain_in
			{
			    float2 in_var_TEXCOORD0 [[user(locn0)]];
			};
			fragment xlatMtlMain_out xlatMtlMain(xlatMtlMain_in in [[stage_in]], {{parameters}} float4 gl_FragCoord [[position]])
			{
			    xlatMtlMain_out out = {};
			{{body}}
			    return out;
			}
			""";
	}

	[Test]
	public async Task HlslccRandomWriteTargetsKeepTheirRegistersAndAtomics()
	{
		MetalStageTranslation translation = MetalTranslation.Translate(RandomWriteHlslcc, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("RWStructuredBuffer<_PixelCounters_Type> _PixelCounters : register(u1);");
			await Assert.That(hlsl).Contains("RWTexture2D<float4> _PixelLog : register(u2);");
			await Assert.That(hlsl).Contains("[earlydepthstencil]\nfout frag(");
			await Assert.That(hlsl).Contains("uint mtl_atomic0;\n\tInterlockedAdd(_PixelCounters[int(0x0)].value[int(0x0) >> 2], 0x1, mtl_atomic0);\n\tu_xlati1 = (int)mtl_atomic0;");
			await Assert.That(hlsl).Contains("InterlockedMax(_PixelCounters[int(0x1)].value[int(0x0) >> 2], u_xlatu3);");
			await Assert.That(hlsl).Contains("_PixelLog[u_xlatu0.xy] = u_xlat1;");
		}
	}

	[Test]
	public async Task HlslccRandomWriteTargetsCompileToTheSourceProgram()
	{
		DxbcContainer original = ShaderRoundTrip.Compile(RandomWriteSource, "frag", "ps_5_0");
		string hlsl = MetalTranslation.Write(null, MetalTranslation.Translate(RandomWriteHlslcc, ShaderType.Fragment));
		DxbcContainer recompiled = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		ProgramMatch match = ProgramComparer.Compare(original, recompiled, ShaderRoundTrip.CreateParameters(original));
		string[] opcodes = [.. recompiled.Program.Instructions.Select(i => i.Opcode.ToString())];

		using (Assert.Multiple())
		{
			await Assert.That(match.BindingsMatched).IsEqualTo(match.Bindings).Because(string.Join("; ", match.Mismatches));
			await Assert.That(opcodes).Contains(nameof(Opcode.imm_atomic_iadd));
			await Assert.That(opcodes).Contains(nameof(Opcode.atomic_umax));
			await Assert.That(opcodes).Contains(nameof(Opcode.store_uav_typed));
			await Assert.That(match.OpcodeSimilarity).IsGreaterThanOrEqualTo(0.9);
		}
	}

	[Test]
	public async Task SpirvCrossBuffersBecomeStructuredAndByteAddressBuffers()
	{
		string source = SpirvCrossFragment("""
			struct type_RWStructuredBuffer_uint
			{
			    uint _m0[1];
			};
			struct Particle
			{
			    float4 position;
			    float4 color;
			};
			struct type_StructuredBuffer_Particle
			{
			    Particle _m0[1];
			};
			struct type_RWByteAddressBuffer
			{
			    uint _m0[1];
			};
			""", """
			device type_RWStructuredBuffer_uint& _Counters [[buffer(1)]], const device type_StructuredBuffer_Particle& _Particles [[buffer(2)]], device type_RWByteAddressBuffer& _Raw [[buffer(3)]],
			""", """
			    uint _40 = atomic_fetch_add_explicit((device atomic_uint*)&_Counters._m0[0u], 1u, memory_order_relaxed);
			    atomic_fetch_min_explicit((device atomic_int*)&_Raw._m0[4u], -3, memory_order_relaxed);
			    uint _52 = _Raw._m0[(_40 & 63u) >> 2u];
			    _Raw._m0[_40 & 15u] = as_type<uint>(in.in_var_TEXCOORD0.x);
			    out.out_var_SV_Target = _Particles._m0[_52].color * as_type<float>(_Raw._m0[1u]);
			""");
		MetalStageTranslation translation = MetalTranslation.Translate(source, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("RWStructuredBuffer<uint> _Counters : register(u1);");
			await Assert.That(hlsl).Contains("StructuredBuffer<Particle> _Particles;");
			await Assert.That(hlsl).Contains("RWByteAddressBuffer _Raw : register(u3);");
			await Assert.That(hlsl).Contains("InterlockedAdd(_Counters[0u], 1u, mtl_atomic0);");
			await Assert.That(hlsl).Contains("uint _40 = mtl_atomic0;");
			await Assert.That(hlsl).Contains("_Raw.InterlockedMin(4u * 4, (int)(-3));");
			await Assert.That(hlsl).Contains("uint _52 = _Raw.Load(((_40 & 63u) >> 2u) * 4);");
			await Assert.That(hlsl).Contains("_Raw.Store((_40 & 15u) * 4, asuint(in_.in_var_TEXCOORD0.x));");
			await Assert.That(hlsl).Contains("_Particles[_52].color * asfloat(_Raw.Load(1u * 4))");
		}
	}

	[Test]
	public async Task SpirvCrossStrongCompareExchangeLoopBecomesOneExchange()
	{
		string source = SpirvCrossFragment("""
			struct type_RWStructuredBuffer_uint
			{
			    uint _m0[1];
			};
			""", """
			device type_RWStructuredBuffer_uint& _Lock [[buffer(1)]],
			""", """
			    uint _31;
			    do
			    {
			        _31 = 0u;
			    } while (!atomic_compare_exchange_weak_explicit((device atomic_uint*)&_Lock._m0[0u], &_31, 1u, memory_order_relaxed, memory_order_relaxed) && _31 == 0u);
			    out.out_var_SV_Target = float4(float(_31));
			""");
		MetalStageTranslation translation = MetalTranslation.Translate(source, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("_31 = 0u;\n\t}\n\tInterlockedCompareExchange(_Lock[0u], _31, 1u, _31);");
			await Assert.That(hlsl).DoesNotContain("do\n");
			await Assert.That(program.Program.Instructions.Any(i => i.Opcode == Opcode.imm_atomic_cmp_exch)).IsTrue();
		}
	}

	[Test]
	public async Task AtomicResultsReadInConditionsAreComputedFirst()
	{
		string source = SpirvCrossFragment("""
			struct type_RWStructuredBuffer_int
			{
			    int _m0[1];
			};
			""", """
			device type_RWStructuredBuffer_int& _Slots [[buffer(1)]],
			""", """
			    if (atomic_exchange_explicit((device atomic_int*)&_Slots._m0[2u], 5, memory_order_relaxed) == 5)
			    {
			        discard_fragment();
			    }
			    int _18 = 0;
			    bool _20 = atomic_compare_exchange_weak_explicit((device atomic_int*)&_Slots._m0[3u], &_18, 7, memory_order_relaxed, memory_order_relaxed);
			    atomic_exchange_explicit((device atomic_int*)&_Slots._m0[5u], 1, memory_order_relaxed);
			    out.out_var_SV_Target = float4(float(_20));
			""");
		MetalStageTranslation translation = MetalTranslation.Translate(source, ShaderType.Fragment);
		string hlsl = MetalTranslation.Write(null, translation);

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("int mtl_atomic0;\n\tInterlockedExchange(_Slots[2u], 5, mtl_atomic0);\n\tif (mtl_atomic0 == 5)");
			await Assert.That(hlsl).Contains("int mtl_atomic1 = _18;\n\tInterlockedCompareExchange(_Slots[3u], mtl_atomic1, 7, _18);\n\tbool _20 = _18 == mtl_atomic1;");
			await Assert.That(hlsl).Contains("int mtl_atomic2; InterlockedExchange(_Slots[5u], 1, mtl_atomic2);");
		}
	}

	[Test]
	public async Task AtomicsWhoseResultCannotBeComputedFirstAreReported()
	{
		string source = SpirvCrossFragment("""
			struct type_RWStructuredBuffer_uint
			{
			    uint _m0[1];
			};
			""", """
			device type_RWStructuredBuffer_uint& _Counter [[buffer(1)]],
			""", """
			    while (atomic_fetch_add_explicit((device atomic_uint*)&_Counter._m0[0u], 1u, memory_order_relaxed) < 4u)
			    {
			    }
			    atomic_fetch_max_explicit((device atomic_int*)&_Counter._m0[1u], -1, memory_order_relaxed);
			    out.out_var_SV_Target = float4(1.0);
			""");
		MetalStageTranslation translation = MetalTranslation.Translate(source, ShaderType.Fragment);

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).Contains("atomic_fetch_add_explicit where its result cannot be read");
			// HLSL takes the signedness of a maximum from the memory, which is unsigned here.
			await Assert.That(translation.Unsupported).Contains("atomic_fetch_max_explicit on memory of the other signedness");
		}
	}

	[Test]
	public async Task ReadWriteResourcesOfBothStagesKeepTheFragmentRegisters()
	{
		// The vertex program declares the same resources, but only fragment programs give them their registers.
		MetalStageTranslation vertex = MetalTranslation.Translate(MetalTranslation.Header + """
			struct _Buf_Type
			{
			    uint value[1];
			};
			struct Mtl_VertexIn
			{
			    float4 POSITION0 [[ attribute(0) ]] ;
			};
			struct Mtl_VertexOut
			{
			    float4 mtl_Position [[ position ]];
			    float2 TEXCOORD0 [[ user(TEXCOORD0) ]];
			};
			vertex Mtl_VertexOut xlatMtlMain(
			    device _Buf_Type *_Buf [[ buffer(1) ]],
			    texture2d<float, access::write > _Log [[ texture(2) ]] ,
			    Mtl_VertexIn input [[ stage_in ]])
			{
			    Mtl_VertexOut output;
			    output.mtl_Position = input.POSITION0;
			    output.TEXCOORD0.xy = float2(as_type<float>(_Buf[int(0x0)].value[(0x0 >> 2) + 0]), 0.0);
			    _Log.write(input.POSITION0, uint2(0x0u, 0x0u));
			    return output;
			}
			""", ShaderType.Vertex);
		MetalStageTranslation fragment = MetalTranslation.Translate(MetalTestShaders.Fragment("""
			    device _Buf_Type *_Buf [[ buffer(1) ]],
			    texture2d<float, access::write > _Log [[ texture(2) ]] ,
			""", """
			    _Buf[int(0x1)].value[(0x0 >> 2)] = as_type<uint>(input.TEXCOORD0.x);
			    _Log.write(float4(input.TEXCOORD0.xy, 0.0, 1.0), uint2(0x1u, 0x0u));
			    output.SV_Target0 = float4(1.0);
			""", """
			struct _Buf_Type
			{
			    uint value[1];
			};
			"""), ShaderType.Fragment);
		MetalVariantWriter writer = new(vertex, fragment);
		string hlsl = MetalTranslation.Write(vertex, fragment);

		ShaderRoundTrip.Compile(hlsl, "vert", "vs_5_0");
		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(vertex.Unsupported).IsEmpty();
			await Assert.That(fragment.Unsupported).IsEmpty();
			await Assert.That(writer.Conflicts).IsEmpty();
			await Assert.That(writer.Declarations.Count(d => d.Name == "_Buf")).IsEqualTo(1);
			await Assert.That(writer.Declarations.Count(d => d.Name == "_Log")).IsEqualTo(1);
			await Assert.That(hlsl).Contains("RWStructuredBuffer<_Buf_Type> _Buf : register(u1);");
			await Assert.That(hlsl).Contains("RWTexture2D<float4> _Log : register(u2);");
		}
	}

	[Test]
	public async Task RegistersOfReadWriteResourcesAvoidTheFirstRenderTargetAndEachOther()
	{
		Dictionary<string, int> registers = MslDeviceBuffers.AssignRegisters([("a", 0), ("b", 2), ("c", 2), ("d", 5)]);

		using (Assert.Multiple())
		{
			await Assert.That(registers["b"]).IsEqualTo(2);
			await Assert.That(registers["d"]).IsEqualTo(5);
			await Assert.That(registers["a"]).IsEqualTo(1);
			await Assert.That(registers["c"]).IsEqualTo(3);
		}
	}
}
