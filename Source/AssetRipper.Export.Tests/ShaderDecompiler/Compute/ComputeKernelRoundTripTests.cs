using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Compiles compute kernels, decompiles them, compiles the output again and checks that it matches the original programs.
/// </summary>
/// <remarks>
/// The compiler only exists on Windows, so these tests skip elsewhere. "Same program" means the recompiled kernel has
/// exactly the instructions and bindings of the original.
/// </remarks>
internal class ComputeKernelRoundTripTests
{
	[Test]
	public async Task GroupSharedReductionKeepsItsMemoryAndBarriers()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			StructuredBuffer<float4> _Input;
			RWStructuredBuffer<float> _Sums;
			uint _Count;
			groupshared float sharedSums[64];
			[numthreads(64, 1, 1)]
			void CSReduce(uint3 groupId : SV_GroupID, uint groupIndex : SV_GroupIndex, uint3 dispatchId : SV_DispatchThreadID)
			{
				sharedSums[groupIndex] = dispatchId.x < _Count ? length(_Input[dispatchId.x]) : 0.0;
				GroupMemoryBarrierWithGroupSync();
				[unroll] for (uint stride = 32; stride > 0; stride >>= 1)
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
			""", "CSReduce");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("groupshared uint groupShared0[64];");
			await Assert.That(result.Source).Contains("GroupMemoryBarrierWithGroupSync();");
			await Assert.That(result.Source).Contains("[numthreads(64, 1, 1)]");
			await Assert.That(result.Source).Contains("uint vThreadIDInGroupFlattened : SV_GroupIndex");
			await Assert.That(result.Decompilation.Passes[0].Status).IsEqualTo(DecompilationStatus.Ok);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task StructuredGroupSharedMemoryKeepsItsStride()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWStructuredBuffer<float4> _Output;
			groupshared float4 tile[32];
			[numthreads(32, 1, 1)]
			void CSTile(uint index : SV_GroupIndex, uint3 id : SV_DispatchThreadID)
			{
				tile[index] = float4(id.x, id.y, index, 1.0);
				GroupMemoryBarrierWithGroupSync();
				_Output[id.x] = tile[31 - index].yzwx + tile[index ^ 1].x;
			}
			""", "CSTile");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("groupshared groupShared0_Element groupShared0[32];");
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.dcl_tgsm_structured).Single().Declaration!.Stride).IsEqualTo(16);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task RawGroupSharedMemoryKeepsItsByteAddressing()
	{
		// A groupshared variable that is not an array is raw memory: a counter, or a struct of dwords.
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWStructuredBuffer<uint> _Out;
			struct Totals { uint data[3]; };
			groupshared uint counter;
			groupshared Totals totals;
			[numthreads(8, 1, 1)]
			void CSRaw(uint index : SV_GroupIndex)
			{
				if (index == 0)
				{
					counter = 0;
				}
				totals.data[index % 3] = index;
				GroupMemoryBarrierWithGroupSync();
				uint before;
				InterlockedAdd(counter, 1, before);
				InterlockedMax(counter, index);
				InterlockedAdd(totals.data[1], before);
				GroupMemoryBarrierWithGroupSync();
				_Out[index] = counter + before + totals.data[(index + 1) % 3];
			}
			""", "CSRaw");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("groupshared uint groupShared0;");
			await Assert.That(result.Source).Contains("groupshared groupShared1_Element groupShared1;");
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.dcl_tgsm_raw).Count).IsEqualTo(2);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task StructuredBufferAtomicsKeepTheirOperations()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			struct Particle { float3 position; uint flags; };
			StructuredBuffer<Particle> _Particles;
			RWStructuredBuffer<uint> _Histogram;
			[numthreads(64, 1, 1)]
			void CSHistogram(uint3 id : SV_DispatchThreadID)
			{
				Particle particle = _Particles[id.x];
				uint bucket = min((uint)(saturate(particle.position.y) * 15.0), 15u);
				uint previous;
				InterlockedAdd(_Histogram[bucket], 1u, previous);
				InterlockedMax(_Histogram[16], previous);
				InterlockedMin(_Histogram[17], particle.flags);
				InterlockedOr(_Histogram[18], particle.flags);
				InterlockedAnd(_Histogram[19], particle.flags);
				InterlockedXor(_Histogram[20], previous);
				uint original;
				InterlockedCompareExchange(_Histogram[21], 0u, id.x, original);
				uint exchanged;
				InterlockedExchange(_Histogram[22 + (original & 1u)], id.x, exchanged);
				InterlockedCompareStore(_Histogram[24], exchanged, id.y);
			}
			""", "CSHistogram");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("InterlockedAdd(_Histogram[");
			await Assert.That(result.Source).Contains("InterlockedCompareExchange(_Histogram[21u].data[0], 0u, ");
			await Assert.That(result.Source).Contains("InterlockedExchange(");
			await Assert.That(result.Source).Contains("InterlockedCompareStore(");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task SignedAtomicsOnStructuredElementsStaySigned()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWStructuredBuffer<int> _Bounds;
			[numthreads(64, 1, 1)]
			void CSBounds(uint3 id : SV_DispatchThreadID)
			{
				int value = (int)id.x - 32;
				int before;
				InterlockedMax(_Bounds[0], value, before);
				InterlockedMin(_Bounds[1], value);
				_Bounds[2 + id.x] = before;
			}
			""", "CSBounds");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("int data[1];");
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.imm_atomic_imax)).IsNotEmpty();
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.atomic_imin)).IsNotEmpty();
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task AppendBufferElementsAreAppended()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			struct Particle { float3 position; float3 velocity; uint flags; };
			StructuredBuffer<Particle> _Particles;
			AppendStructuredBuffer<Particle> _Alive;
			float _DeltaTime;
			[numthreads(32, 1, 1)]
			void CSAppend(uint3 id : SV_DispatchThreadID)
			{
				Particle particle = _Particles[id.x];
				particle.position += particle.velocity * _DeltaTime;
				if ((particle.flags & 1u) != 0u)
				{
					_Alive.Append(particle);
				}
			}
			""", "CSAppend");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("AppendStructuredBuffer<_Alive_Element> _Alive : register(u0);");
			await Assert.That(result.Source).Contains("_Alive_Element append0 = (_Alive_Element)0;");
			await Assert.That(result.Source).Contains("_Alive.Append(append0);");
			await Assert.That(result.Decompilation.Passes[0].Status).IsEqualTo(DecompilationStatus.Ok);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task ConsumeBufferElementsAreConsumed()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			struct Item { float4 color; uint id; };
			ConsumeStructuredBuffer<Item> _Pending;
			RWStructuredBuffer<float4> _Colors;
			[numthreads(16, 1, 1)]
			void CSConsume(uint3 id : SV_DispatchThreadID)
			{
				Item item = _Pending.Consume();
				_Colors[item.id] = item.color * 2.0;
			}
			""", "CSConsume");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("ConsumeStructuredBuffer<_Pending_Element> _Pending");
			await Assert.That(result.Source).Contains("_Pending_Element consume0 = _Pending.Consume();");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task CountersOfStructuredViewsAreIncremented()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWStructuredBuffer<uint> _List;
			[numthreads(8, 1, 1)]
			void CSCount(uint3 id : SV_DispatchThreadID)
			{
				uint index = _List.IncrementCounter();
				_List[index] = id.x;
			}
			""", "CSCount");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("_List.IncrementCounter()");
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.dcl_uav_structured).Single().Token & 0x800000u).IsNotEqualTo(0u);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task ByteAddressBuffersKeepTheirLoadsStoresAndAtomics()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWByteAddressBuffer _Raw;
			ByteAddressBuffer _Attributes;
			[numthreads(16, 1, 1)]
			void CSByteAddress(uint3 id : SV_DispatchThreadID, uint3 groupThread : SV_GroupThreadID)
			{
				uint address = id.x * 16u;
				uint4 data = _Raw.Load4(address);
				float3 position = asfloat(_Attributes.Load3(id.x * 12u));
				data = data.wzyx ^ uint4(id.x, groupThread.x, asuint(position.x), _Attributes.Load(4u));
				_Raw.Store4(address, data);
				_Raw.Store2(address + 64u, asuint(position.yz));
				uint old;
				_Raw.InterlockedAdd(0, 1u, old);
				_Raw.InterlockedMax(8, asint(position.z));
				_Raw.Store(address + 4u, asuint(float(old) * 0.5));
			}
			""", "CSByteAddress");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("_Attributes.Load3(");
			await Assert.That(result.Source).Contains("_Raw.Store2(");
			await Assert.That(result.Source).Contains("_Raw.InterlockedAdd(0u, 1u, atomic");
			await Assert.That(result.Source).Contains("_Raw.InterlockedMax(8u, asint(");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task TypedViewsWithAtomicsOrScalarLoadsHaveOneComponent()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWTexture2D<uint> _Counts;
			RWBuffer<float> _Values;
			RWTexture2D<float4> _Colors;
			[numthreads(8, 8, 1)]
			void CSTyped(uint3 id : SV_DispatchThreadID)
			{
				uint before;
				InterlockedAdd(_Counts[id.xy], 2u, before);
				float value = _Values[id.x] + before;
				_Values[id.x + 1] = value;
				_Colors[id.xy] = float4(value, id.x, id.y, 1.0);
			}
			""", "CSTyped");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<uint> _Counts");
			await Assert.That(result.Source).Contains("RWBuffer<float> _Values");
			await Assert.That(result.Source).Contains("RWTexture2D<float4> _Colors");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task ViewsThatOnlyClearsWriteDeclareOneComponent()
	{
		// A clear compiles to the same store for any component count; views that only clears write are mostly uint textures
		// and indirect argument buffers, so without other kernels they get one component.
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWTexture2D<uint> _Target;
			RWBuffer<uint> _IndirectArgs;
			[numthreads(1, 1, 1)]
			void CSClear(uint3 id : SV_DispatchThreadID)
			{
				_Target[id.xy] = 0;
				_IndirectArgs[0] = 0;
				_IndirectArgs[1] = 1;
				_IndirectArgs[2] = 1;
			}
			""", "CSClear");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<uint> _Target");
			await Assert.That(result.Source).Contains("RWBuffer<uint> _IndirectArgs");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task StoresOfOneReplicatedValueDeclareOneComponent()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			Texture2D<float4> _Source;
			RWTexture2D<float> _Luminance;
			[numthreads(8, 8, 1)]
			void CSLuminance(uint3 id : SV_DispatchThreadID)
			{
				_Luminance[id.xy] = dot(_Source.Load(int3(id.xy, 0)).rgb, float3(0.2126, 0.7152, 0.0722));
			}
			""", "CSLuminance");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<float> _Luminance");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task StoresOfTwoAndThreeComponentsDeclareThem()
	{
		// The compiler pads a stored value into four lanes by repeating its first component: r0.zwzz, r0.xyzx. When it computes
		// the padding lanes instead (float4(a, b, a, a) * 2 - 1), the store does not show the count and the view keeps four.
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			Texture2D<float4> _Source;
			RWTexture2D<float2> _Velocity;
			RWTexture2D<float3> _Normal;
			RWBuffer<uint2> _Pairs;
			[numthreads(8, 8, 1)]
			void CSSplit(uint3 id : SV_DispatchThreadID)
			{
				float4 value = _Source.Load(int3(id.xy, 0));
				_Velocity[id.xy] = value.zw;
				_Normal[id.xy] = value.xyz;
				_Pairs[id.x] = id.yx;
			}
			""", "CSSplit");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<float2> _Velocity");
			await Assert.That(result.Source).Contains("RWTexture2D<float3> _Normal");
			await Assert.That(result.Source).Contains("RWBuffer<uint2> _Pairs");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task LoadsOfOtherComponentsKeepFourComponents()
	{
		// Typed loads from four-component views read one lane at a time; a lane other than x shows the view has more than one.
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			RWTexture2D<float4> _Colors;
			RWStructuredBuffer<float> _Green;
			[numthreads(8, 8, 1)]
			void CSGreen(uint3 id : SV_DispatchThreadID)
			{
				_Green[id.x] = _Colors[id.xy].y;
			}
			""", "CSGreen");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<float4> _Colors");
			await Assert.That(result.Source).Contains("_Colors[");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task ClearKernelsTakeTheComponentCountOfTheOtherKernels()
	{
		// The clear of _Color alone would narrow it; the kernel that writes a whole color shows it has four components.
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			Texture2D<float4> _Source;
			RWTexture2D<float> _Mask;
			RWTexture2D<float4> _Color;
			[numthreads(8, 8, 1)]
			void CSClear(uint3 id : SV_DispatchThreadID)
			{
				_Mask[id.xy] = 0;
				_Color[id.xy] = 0;
			}
			[numthreads(8, 8, 1)]
			void CSWrite(uint3 id : SV_DispatchThreadID)
			{
				float4 color = _Source.Load(int3(id.xy, 0));
				_Mask[id.xy] = color.a;
				_Color[id.xy] = color.bgra;
			}
			""", "CSClear", "CSWrite");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("RWTexture2D<float> _Mask : register(u0);");
			await Assert.That(result.Source).DoesNotContain("RWTexture2D<float4> _Mask");
			await Assert.That(result.Source).Contains("RWTexture2D<float4> _Color : register(u1);");
			await Assert.That(result.Source).DoesNotContain("RWTexture2D<float> _Color");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[1], result.Source);
		}
	}

	[Test]
	public async Task AppendIndexUsedElsewhereIsAnErrorLineAndPartial()
	{
		// HLSL cannot use the index of an appended element, so this program is built by removing the order preserving counter
		// flag from a RWStructuredBuffer whose IncrementCounter index is also written elsewhere: the view then looks like an
		// append buffer whose allocation cannot become Append.
		const string Source = """
			RWStructuredBuffer<uint> _List;
			RWStructuredBuffer<uint> _Indices;
			[numthreads(8, 1, 1)]
			void CSCount(uint3 id : SV_DispatchThreadID)
			{
				uint index = _List.IncrementCounter();
				_List[index] = id.x;
				_Indices[id.x] = index;
			}
			""";
		byte[] code = ComputeRoundTrip.Compile(Source, "CSCount", []);
		ShdrInstruction declaration = ComputeRoundTrip.Find(DxbcContainer.Parse(code), Opcode.dcl_uav_structured).Single(d => (d.Token & 0x800000u) != 0);
		byte[] patched = ClearFlag(code, declaration.Token, 0x800000u);
		DxbcContainer container = DxbcContainer.Parse(patched);
		ComputeKernelProgram program = new(patched, ShaderRoundTrip.CreateParameters(container), [ShaderKeywordSet.Empty], []);
		ComputeKernelSource kernel = new(0, "CSCount", [program], new HashSet<string>(StringComparer.Ordinal), []);

		(string text, ShaderDecompilationResult result) = ComputeRoundTrip.Decompile([kernel]);
		StageReport stage = result.Passes[0].Variants[0].Stages[0];

		using (Assert.Multiple())
		{
			await Assert.That(ComputeRoundTrip.Find(container, Opcode.dcl_uav_structured).All(d => (d.Token & 0x800000u) == 0)).IsTrue();
			await Assert.That(text).Contains("// ERROR: not decompiled exactly: imm_atomic_alloc u0:");
			await Assert.That(text).Contains("_List.IncrementCounter()");
			await Assert.That(stage.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(stage.UnsupportedInstructions.Single()).StartsWith("imm_atomic_alloc u0:");
			await Assert.That(result.Passes[0].Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(D3DShaderCompiler.Compile(text, "CSCount", "cs_5_0", ["DECOMPILED_KERNEL_0"]).Success).IsTrue();
		}
	}

	/// <summary>
	/// Clears <paramref name="flag"/> in the only occurrence of the instruction token <paramref name="token"/>.
	/// </summary>
	private static byte[] ClearFlag(byte[] code, uint token, uint flag)
	{
		byte[] patched = [.. code];
		int found = -1;
		for (int i = 0; i + 4 <= patched.Length; i += 4)
		{
			if (BinaryPrimitives.ReadUInt32LittleEndian(patched.AsSpan(i)) == token)
			{
				if (found >= 0)
				{
					throw new InvalidOperationException("The token occurs more than once.");
				}
				found = i;
			}
		}
		if (found < 0)
		{
			throw new InvalidOperationException("The token does not occur.");
		}
		BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(found), token & ~flag);
		return patched;
	}

	[Test]
	[Arguments("GroupMemoryBarrier")]
	[Arguments("GroupMemoryBarrierWithGroupSync")]
	[Arguments("DeviceMemoryBarrier")]
	[Arguments("DeviceMemoryBarrierWithGroupSync")]
	[Arguments("AllMemoryBarrier")]
	[Arguments("AllMemoryBarrierWithGroupSync")]
	public async Task BarriersCompileToTheSameSync(string barrier)
	{
		string source = ComputeSourceFor(barrier);
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run(source, "CSBarrier");

		uint[] original = SyncFlags(DxbcContainer.Parse(ComputeRoundTrip.Compile(source, "CSBarrier", [])));
		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains($"{barrier}();");
			await Assert.That(SyncFlags(result.Recompiled[0])).IsEquivalentTo(original);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}

		static uint[] SyncFlags(DxbcContainer container)
		{
			return [.. ComputeRoundTrip.Find(container, Opcode.sync).Select(s => s.Controls)];
		}
	}

	private static string ComputeSourceFor(string barrier)
	{
		return $$"""
			RWStructuredBuffer<uint> _Output;
			groupshared uint shared0[64];
			[numthreads(64, 1, 1)]
			void CSBarrier(uint index : SV_GroupIndex, uint3 id : SV_DispatchThreadID)
			{
				shared0[index] = id.x;
				_Output[id.x] = index;
				{{barrier}}();
				_Output[id.x + 64] = shared0[63 - index] + _Output[id.x ^ 1];
			}
			""";
	}

	[Test]
	public async Task BufferAndViewSizeQueriesKeepTheirResults()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			struct Item { float4 a; float2 b; };
			StructuredBuffer<Item> _Items;
			ByteAddressBuffer _Bytes;
			Buffer<float4> _Typed;
			RWTexture2D<float4> _Target;
			RWStructuredBuffer<uint> _Sizes;
			[numthreads(1, 1, 1)]
			void CSSizes()
			{
				uint count, stride;
				_Items.GetDimensions(count, stride);
				uint bytes;
				_Bytes.GetDimensions(bytes);
				uint elements;
				_Typed.GetDimensions(elements);
				uint width, height;
				_Target.GetDimensions(width, height);
				_Sizes[0] = count;
				_Sizes[1] = bytes;
				_Sizes[2] = elements;
				_Sizes[3] = width * height + stride;
			}
			""", "CSSizes");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("_Items.GetDimensions(bufinfo");
			await Assert.That(result.Source).Contains("_Target.GetDimensions(resinfo");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task KernelsOfOneFileKeepTheirOwnBindings()
	{
		const string Source = """
			RWStructuredBuffer<float> _Sums;
			RWStructuredBuffer<uint> _Histogram;
			RWByteAddressBuffer _Raw;
			RWTexture3D<float4> _Volume;
			Texture2D<float4> _Input;
			SamplerState sampler_linear_clamp;
			uint _Count;
			float4 _Tint;
			[numthreads(64, 1, 1)]
			void CSFirst(uint3 id : SV_DispatchThreadID)
			{
				_Sums[id.x] = id.x < _Count ? 1.0 : 0.0;
				InterlockedAdd(_Histogram[id.x & 15u], 1u);
			}
			[numthreads(4, 4, 4)]
			void CSSecond(uint3 id : SV_DispatchThreadID)
			{
				float4 sampled = _Input.SampleLevel(sampler_linear_clamp, (float2(id.xy) + 0.5) / 16.0, 0);
				_Volume[id] = sampled * _Tint;
				_Raw.Store(id.x * 4u, asuint(sampled.x));
				InterlockedAdd(_Histogram[16], 1u);
			}
			""";
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run(Source, "CSFirst", "CSSecond");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("#pragma kernel CSFirst DECOMPILED_KERNEL_0");
			await Assert.That(result.Source).Contains("#pragma kernel CSSecond DECOMPILED_KERNEL_1");
			await Assert.That(result.Source).Contains("RWTexture3D<float4> _Volume");
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[1], result.Source);
		}
	}

	[Test]
	public async Task GloballyCoherentViewsStayCoherent()
	{
		ComputeRoundTrip.Result result = ComputeRoundTrip.Run("""
			globallycoherent RWByteAddressBuffer _Shared;
			[numthreads(32, 1, 1)]
			void CSCoherent(uint3 id : SV_DispatchThreadID)
			{
				_Shared.Store(id.x * 4u, id.x);
				DeviceMemoryBarrierWithGroupSync();
				_Shared.Store(id.x * 4u + 128u, _Shared.Load((id.x ^ 1u) * 4u));
			}
			""", "CSCoherent");

		using (Assert.Multiple())
		{
			await Assert.That(result.Source).Contains("globallycoherent RWByteAddressBuffer _Shared");
			await Assert.That(ComputeRoundTrip.Find(result.Recompiled[0], Opcode.dcl_uav_raw).Single().Token & 0x10000u).IsNotEqualTo(0u);
			await ComputeRoundTrip.AssertSameProgram(result.Kernels[0], result.Source);
		}
	}

	[Test]
	public async Task UnconvertibleKernelIsAnEmptyFailedKernel()
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		ComputeKernelProgram broken = new([0x44, 0x58, 0x42, 0x43, 1, 2, 3], new ShaderParameters(), [ShaderKeywordSet.Empty], [8, 1, 1]);
		ComputeKernelSource kernel = new(0, "CSBroken", [broken], new HashSet<string>(StringComparer.Ordinal), []);

		(string text, ShaderDecompilationResult result) = ComputeRoundTrip.Decompile([kernel]);

		using (Assert.Multiple())
		{
			await Assert.That(text).Contains("[numthreads(8, 1, 1)]\nvoid CSBroken()\n{\n}");
			await Assert.That(result.Passes[0].Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(result.Passes[0].Variants[0].Status).IsEqualTo(DecompilationStatus.Failed);
			await Assert.That(D3DShaderCompiler.Compile(text, "CSBroken", "cs_5_0", ["DECOMPILED_KERNEL_0"]).Success).IsTrue();
		}
	}
}
