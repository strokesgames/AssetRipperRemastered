using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Metal;
using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Tests for the atomic functions besides add, minimum, maximum and exchange, and for atomics in places HLSL cannot keep them.
/// </summary>
internal class MslAtomicFunctionTests
{
	/// <summary>
	/// The SPIRV-Cross buffer types of the tests: unsigned and signed structured buffers and a raw buffer.
	/// </summary>
	private const string BufferTypes = """
		struct type_RWStructuredBuffer_uint
		{
		    uint _m0[1];
		};
		struct type_RWStructuredBuffer_int
		{
		    int _m0[1];
		};
		struct type_RWByteAddressBuffer
		{
		    uint _m0[1];
		};
		""";

	private const string BufferParameters = """
		device type_RWStructuredBuffer_uint& _Acc [[buffer(1)]], device type_RWStructuredBuffer_int& _Slots [[buffer(2)]], device type_RWByteAddressBuffer& _Raw [[buffer(3)]],
		""";

	private static (MetalStageTranslation Translation, string Hlsl) Translate(string body)
	{
		string source = MslDeviceBufferTests.SpirvCrossFragment(BufferTypes, BufferParameters, body);
		MetalStageTranslation translation = MetalTranslation.Translate(source, ShaderType.Fragment);
		return (translation, MetalTranslation.Write(null, translation));
	}

	private static bool Uses(DxbcContainer program, Opcode opcode)
	{
		return program.Program.Instructions.Any(i => i.Opcode == opcode);
	}

	[Test]
	public async Task SubtractionsAddTheNegatedOperandInTheTypeOfTheAtomic()
	{
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    uint _20 = atomic_fetch_sub_explicit((device atomic_uint*)&_Acc._m0[0u], 2u, memory_order_relaxed);
			    atomic_fetch_sub_explicit((device atomic_int*)&_Slots._m0[1u], 3, memory_order_relaxed);
			    atomic_fetch_sub_explicit((device atomic_uint*)&_Raw._m0[4u], _20, memory_order_relaxed);
			    out.out_var_SV_Target = float4(float(_20));
			""");

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("InterlockedAdd(_Acc[0u], 0u - 2u, mtl_atomic0);");
			await Assert.That(hlsl).Contains("InterlockedAdd(_Slots[1u], -3);");
			await Assert.That(hlsl).Contains("_Raw.InterlockedAdd(4u * 4, 0u - _20);");
			await Assert.That(Uses(program, Opcode.imm_atomic_iadd)).IsTrue();
			await Assert.That(Uses(program, Opcode.atomic_iadd)).IsTrue();
		}
	}

	[Test]
	public async Task LoadsAndStoresAccessTheMemory()
	{
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    uint _20 = atomic_load_explicit((device atomic_uint*)&_Acc._m0[2u], memory_order_relaxed);
			    int _21 = atomic_load_explicit((device atomic_int*)&_Raw._m0[5u], memory_order_relaxed);
			    atomic_store_explicit((device atomic_uint*)&_Acc._m0[3u], _20 + 1u, memory_order_relaxed);
			    atomic_store_explicit((device atomic_uint*)&_Raw._m0[6u], 7u, memory_order_relaxed);
			    out.out_var_SV_Target = float4(float(_20), float(_21), 0.0, 1.0);
			""");

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("uint _20 = _Acc[2u];");
			await Assert.That(hlsl).Contains("int _21 = (int)_Raw.Load(5u * 4);");
			await Assert.That(hlsl).Contains("_Acc[3u] = _20 + 1u;");
			await Assert.That(hlsl).Contains("_Raw.Store(6u * 4, 7u);");
			await Assert.That(Uses(program, Opcode.ld_structured)).IsTrue();
			await Assert.That(Uses(program, Opcode.store_raw)).IsTrue();
		}
	}

	[Test]
	public async Task BitwiseAtomicsBecomeInterlockedAndOrAndXor()
	{
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    uint _20 = atomic_fetch_and_explicit((device atomic_uint*)&_Acc._m0[0u], 0xFFu, memory_order_relaxed);
			    atomic_fetch_or_explicit((device atomic_uint*)&_Acc._m0[1u], 0x100u, memory_order_relaxed);
			    atomic_fetch_xor_explicit((device atomic_uint*)&_Raw._m0[2u], _20, memory_order_relaxed);
			    out.out_var_SV_Target = float4(float(_20));
			""");

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("InterlockedAnd(_Acc[0u], 0xFFu, mtl_atomic0);");
			await Assert.That(hlsl).Contains("InterlockedOr(_Acc[1u], 0x100u);");
			await Assert.That(hlsl).Contains("_Raw.InterlockedXor(2u * 4, _20);");
			await Assert.That(Uses(program, Opcode.imm_atomic_and)).IsTrue();
			await Assert.That(Uses(program, Opcode.atomic_or)).IsTrue();
			await Assert.That(Uses(program, Opcode.atomic_xor)).IsTrue();
		}
	}

	[Test]
	public async Task CompareAndSwapLoopsStayLoopsAndAreReported()
	{
		// A float addition by compare and swap: the desired value depends on the expected one, so every retry recomputes it.
		// The second loop has SPIRV-Cross's condition but another body, the third compares with another value.
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    uint _e = _Acc._m0[0u];
			    uint _d;
			    do
			    {
			        _d = as_type<uint>(as_type<float>(_e) + in.in_var_TEXCOORD0.x);
			    } while (!atomic_compare_exchange_weak_explicit((device atomic_uint*)&_Acc._m0[0u], &_e, _d, memory_order_relaxed, memory_order_relaxed));
			    uint _f;
			    do
			    {
			        _f = 0u;
			        _d = _f + 1u;
			    } while (!atomic_compare_exchange_weak_explicit((device atomic_uint*)&_Acc._m0[1u], &_f, _d, memory_order_relaxed, memory_order_relaxed) && _f == 0u);
			    uint _g;
			    do
			    {
			        _g = 0u;
			    } while (!atomic_compare_exchange_weak_explicit((device atomic_uint*)&_Acc._m0[2u], &_g, 1u, memory_order_relaxed, memory_order_relaxed) && _g == 5u);
			    out.out_var_SV_Target = float4(float(_d));
			""");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).Contains("atomic compare and exchange where its result cannot be read");
			await Assert.That(hlsl.Split('\n').Count(l => l.Trim() == "do")).IsEqualTo(3);
			await Assert.That(hlsl).DoesNotContain("InterlockedCompareExchange");
		}
	}

	[Test]
	public async Task AtomicsInConditionallyEvaluatedOperandsAreReported()
	{
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    uint _v = (in.in_var_TEXCOORD0.x > 0.5) ? atomic_fetch_add_explicit((device atomic_uint*)&_Acc._m0[0u], 1u, memory_order_relaxed) : 0u;
			    if (in.in_var_TEXCOORD0.y > 0.5 && atomic_fetch_add_explicit((device atomic_uint*)&_Acc._m0[1u], 1u, memory_order_relaxed) == 0u)
			    {
			        discard_fragment();
			    }
			    if (in.in_var_TEXCOORD0.y < 0.25 || atomic_exchange_explicit((device atomic_int*)&_Slots._m0[2u], 4, memory_order_relaxed) == 4)
			    {
			        discard_fragment();
			    }
			    out.out_var_SV_Target = float4(float(_v));
			""");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).Contains("atomic_fetch_add_explicit in an operand that is evaluated only conditionally");
			await Assert.That(translation.Unsupported).Contains("atomic_exchange_explicit in an operand that is evaluated only conditionally");
			await Assert.That(hlsl).DoesNotContain("Interlocked");
		}
	}

	[Test]
	public async Task AtomicsInOperandsThatAreAlwaysEvaluatedAreComputedFirst()
	{
		(MetalStageTranslation translation, string hlsl) = Translate("""
			    if (atomic_fetch_add_explicit((device atomic_uint*)&_Acc._m0[0u], 1u, memory_order_relaxed) == 0u && in.in_var_TEXCOORD0.y > 0.5)
			    {
			        discard_fragment();
			    }
			    uint _v = (atomic_load_explicit((device atomic_uint*)&_Acc._m0[1u], memory_order_relaxed) > 3u) ? atomic_load_explicit((device atomic_uint*)&_Acc._m0[2u], memory_order_relaxed) : 0u;
			    out.out_var_SV_Target = float4(float(_v));
			""");

		ShaderRoundTrip.Compile(hlsl, "frag", "ps_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			await Assert.That(hlsl).Contains("uint mtl_atomic0;\n\tInterlockedAdd(_Acc[0u], 1u, mtl_atomic0);\n\tif ((mtl_atomic0 == 0u) && (in_.in_var_TEXCOORD0.y > 0.5))");
			await Assert.That(hlsl).Contains("uint _v = _Acc[1u] > 3u ? _Acc[2u] : 0u;");
		}
	}

	[Test]
	public async Task ConsumeCountersBecomeDecrementCounter()
	{
		MetalStageTranslation translation = MslStageTranslator.TranslateKernel(MslParser.Parse(MetalTranslation.Header + """
			struct _Dead_Type
			{
			    uint value[1];
			};
			kernel void computeMain(
			    device _Dead_Type *_Dead [[ buffer(0) ]],
			    device uint *_Out [[ buffer(1) ]],
			    uint3 mtl_ThreadID [[ thread_position_in_grid ]],
					device atomic_uint* _Dead_counter [[ buffer(2) ]])
			{
			    uint u_xlatu0;
			    u_xlatu0 = atomic_fetch_sub_explicit(_Dead_counter, 1, memory_order::memory_order_relaxed) - 1;
			    _Out[mtl_ThreadID.x] = _Dead[u_xlatu0].value[(0x0 >> 2) + 0];
			    return;
			}
			"""), UnityMetalKernel.EntryPoint, null);
		string hlsl = string.Join("\n", MetalKernelWriter.Write(translation, "CSConsume", [64]));

		DxbcContainer program = ShaderRoundTrip.Compile(hlsl, "CSConsume", "cs_5_0");

		using (Assert.Multiple())
		{
			await Assert.That(translation.Unsupported).IsEmpty();
			// MSL returns the count before the decrement, HLSL the count after it.
			await Assert.That(hlsl).Contains("u_xlatu0 = _Dead.DecrementCounter() + 1u - 1;");
			await Assert.That(Uses(program, Opcode.imm_atomic_consume)).IsTrue();
		}
	}
}
