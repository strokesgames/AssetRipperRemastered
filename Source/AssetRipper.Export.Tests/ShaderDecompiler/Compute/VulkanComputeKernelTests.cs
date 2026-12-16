using AssetRipper.Assets.Collections;
using AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles Vulkan compute kernels and compares the recompiled kernels with the Direct3D programs of the same source.
/// </summary>
/// <remarks>
/// Each SPIR-V module is written by hand in the shape HLSLcc gives the Direct3D program of the HLSL source next to it, the way
/// Unity builds Vulkan kernels; the recompiled kernel must be that Direct3D program again.
/// </remarks>
internal class VulkanComputeKernelTests
{
	private const string StructuredSource = """
		struct Pair
		{
			uint a;
			uint b;
		};
		StructuredBuffer<Pair> _In;
		RWStructuredBuffer<uint> _Out;
		uint _Count;
		[numthreads(64, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			if (id.x < _Count)
			{
				_Out[id.x] = _In[id.x].b + 1u;
			}
		}
		""";

	[Test]
	public async Task StructuredBuffersOfAVulkanKernelRecompileToTheDirect3DProgram()
	{
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint input = kernel.StorageBuffer("_In", 0, 2, false);
		uint output = kernel.StorageBuffer("_Out_origX0X", 1, 1, true);
		uint globals = kernel.Globals(0);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint count = b.Builder.Load(b.Builder.UInt, b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, globals, b.Builder.IntConstant(0)));
		uint inside = b.Builder.Op(SpirvOp.ULessThan, b.Builder.Bool, id, count);
		b.If(inside, () =>
		{
			uint value = b.Builder.Load(b.Builder.UInt, kernel.Word(input, id, 1));
			uint sum = b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, value, b.Builder.UIntConstant(1));
			b.Builder.Store(kernel.Word(output, id, 0), sum);
		});
		byte[] code = kernel.End(function, 64, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [("_Count", 5, 1, 0)], [("_Out", VulkanComputeKernels.ViewBinding(1), -1)],
			"CGlobals", VulkanComputeKernels.GlobalsBinding, [("_In", 0)], ThreadGroupSize: [64, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, StructuredSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(string.Join("; ", result.Passes.SelectMany(p => p.Variants).SelectMany(v => v.Stages).SelectMany(s => s.Reasons)));
			await Assert.That(result.Platform).IsEqualTo(GPUPlatform.Vulkan);
			await Assert.That(result.Text).Contains("// Compute shader decompiled from its Vulkan programs");
			await Assert.That(result.Text).Contains("[numthreads(64, 1, 1)]\nvoid CSMain(uint3 vThreadID : SV_DispatchThreadID)");
			await Assert.That(result.Text).Contains("RWStructuredBuffer<_Out_Element> _Out : register(u0);");
			await Assert.That(result.Text).Contains("uint _Count;");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string GroupSharedSource = """
		RWStructuredBuffer<uint> _Out;
		groupshared uint g_Values[64];
		[numthreads(64, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
		{
			g_Values[index] = id.x;
			GroupMemoryBarrierWithGroupSync();
			_Out[id.x] = g_Values[63 - index];
		}
		""";

	[Test]
	public async Task ThreadGroupMemoryAndOneSyncOfAVulkanKernelRecompileToTheDirect3DProgram()
	{
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint output = kernel.StorageBuffer("_Out_origX0X", 0, 1, true);
		uint words = b.Builder.Array(b.Builder.UInt, 1);
		uint element = b.Builder.Struct(words);
		uint memory = b.Builder.Variable(SpirvStorageClass.Workgroup, b.Builder.Array(element, 64));
		b.Builder.Name(memory, "TGSM0");
		uint groupIndex = b.Builder.BuiltIn(SpirvStorageClass.Input, b.Builder.UInt, SpirvBuiltIn.LocalInvocationIndex);
		kernel.Interface.Add(groupIndex);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint index = b.Builder.Load(b.Builder.UInt, groupIndex);
		b.Builder.Store(b.GroupWord(memory, index), id);
		// HLSLcc writes the one sync as memoryBarrierShared() and barrier().
		b.Builder.Do(SpirvOp.MemoryBarrier, b.Builder.UIntConstant(2), b.Builder.UIntConstant(0x108));
		b.Builder.Do(SpirvOp.ControlBarrier, b.Builder.UIntConstant(2), b.Builder.UIntConstant(2), b.Builder.UIntConstant(0x108));
		uint mirrored = b.Builder.Op(SpirvOp.ISub, b.Builder.UInt, b.Builder.UIntConstant(63), index);
		uint value = b.Builder.Load(b.Builder.UInt, b.GroupWord(memory, mirrored));
		b.Builder.Store(kernel.Word(output, id, 0), value);
		byte[] code = kernel.End(function, 64, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Out", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [64, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, GroupSharedSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("groupshared uint groupShared0[64];");
			await Assert.That(result.Text.Split("GroupMemoryBarrierWithGroupSync();").Length).IsEqualTo(2).Because(result.Text);
			await Assert.That(result.Text).DoesNotContain("GroupMemoryBarrier();");
			await Assert.That(result.Text).Contains("uint vThreadIDInGroupFlattened : SV_GroupIndex");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string AppendSource = """
		struct Item
		{
			uint a;
			uint b;
		};
		AppendStructuredBuffer<Item> _Items;
		[numthreads(32, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			Item item;
			item.a = id.x;
			item.b = id.x * 2u;
			_Items.Append(item);
		}
		""";

	[Test]
	public async Task TheCounterBufferOfAVulkanKernelBecomesTheAppendOfItsBuffer()
	{
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint items = kernel.StorageBuffer("_Items_origX0X", 0, 2, true);
		uint counter = b.CounterBuffer("_Items_origX0X_counterBuf", 1);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint slot = b.Builder.Op(SpirvOp.AtomicIAdd, b.Builder.UInt, b.CounterWord(counter), b.Builder.UIntConstant(1), b.Builder.UIntConstant(0), b.Builder.UIntConstant(1));
		b.Builder.Store(kernel.Word(items, slot, 0), id);
		uint doubled = b.Builder.Op(SpirvOp.IMul, b.Builder.UInt, id, b.Builder.UIntConstant(2));
		b.Builder.Store(kernel.Word(items, slot, 1), doubled);
		byte[] code = kernel.End(function, 32, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Items", VulkanComputeKernels.ViewBinding(0), -1), ("_Items_origX0X_counterBuf", VulkanComputeKernels.ViewBinding(1), -1)],
			ThreadGroupSize: [32, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, AppendSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("AppendStructuredBuffer<_Items_Element> _Items : register(u0);");
			await Assert.That(result.Text).Contains("_Items.Append(append0);");
			await Assert.That(result.Text).DoesNotContain("counterBuf");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string DecrementSource = """
		RWStructuredBuffer<uint> _Pool;
		RWStructuredBuffer<uint> _Out;
		[numthreads(1, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			uint count = _Pool.DecrementCounter();
			_Out[id.x] = count;
		}
		""";

	[Test]
	public async Task DecrementingTheCounterOfAVulkanKernelKeepsTheCountTheProgramReads()
	{
		// HLSLcc reads the counter's new value as the original value it returns minus 1.
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		kernel.StorageBuffer("_Pool_origX0X", 0, 1, true);
		uint counter = b.CounterBuffer("_Pool_origX0X_counterBuf", 1);
		uint output = kernel.StorageBuffer("_Out_origX1X", 2, 1, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint original = b.Builder.Op(SpirvOp.AtomicIAdd, b.Builder.UInt, b.CounterWord(counter), b.Builder.UIntConstant(1), b.Builder.UIntConstant(0), b.Builder.UIntConstant(0xFFFFFFFF));
		uint count = b.Builder.Op(SpirvOp.ISub, b.Builder.UInt, original, b.Builder.UIntConstant(1));
		b.Builder.Store(kernel.Word(output, id, 0), count);
		byte[] code = kernel.End(function, 1, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [],
			[("_Pool", VulkanComputeKernels.ViewBinding(0), -1), ("_Pool_origX0X_counterBuf", VulkanComputeKernels.ViewBinding(1), -1), ("_Out", VulkanComputeKernels.ViewBinding(2), -1)],
			ThreadGroupSize: [1, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, DecrementSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains(".DecrementCounter()");
			await Assert.That(result.Text).Contains("RWStructuredBuffer<_Out_Element> _Out : register(u1);");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string RawSource = """
		RWByteAddressBuffer _Raw;
		[numthreads(16, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			uint address = id.x << 4;
			_Raw.Store(address + 4, _Raw.Load(address));
		}
		""";

	[Test]
	public async Task RawWordsOfAVulkanKernelAreAddressedAtTheOriginalByteAddress()
	{
		// HLSLcc reads the word at byte address a + 4k as buf[(a >> 2) + k].
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint raw = kernel.StorageBuffer("_Raw_origX0X", 0, 0, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint address = b.Builder.Op(SpirvOp.ShiftLeftLogical, b.Builder.UInt, id, b.Builder.UIntConstant(4));
		uint word = b.Builder.Op(SpirvOp.ShiftRightLogical, b.Builder.UInt, address, b.Builder.UIntConstant(2));
		uint next = b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, word, b.Builder.UIntConstant(1));
		uint value = b.Builder.Load(b.Builder.UInt, b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, raw, b.Builder.IntConstant(0), word));
		b.Builder.Store(b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, raw, b.Builder.IntConstant(0), next), value);
		byte[] code = kernel.End(function, 16, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Raw", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [16, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, RawSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Text).Contains("RWByteAddressBuffer _Raw : register(u0);");
			await Assert.That(result.Text).Contains(" + 4u;");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string Load4Source = """
		RWByteAddressBuffer _Raw;
		[numthreads(16, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			uint address = id.x << 4;
			uint4 words = _Raw.Load4(address);
			_Raw.Store(address, words.x + words.y + words.z + words.w);
		}
		""";

	[Test]
	public async Task TheWordLoadsOfALoad4OfAVulkanKernelAreOneLoadAgain()
	{
		// HLSLcc reads the four words of the load one by one.
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint raw = kernel.StorageBuffer("_Raw_origX0X", 0, 0, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint address = b.Builder.Op(SpirvOp.ShiftLeftLogical, b.Builder.UInt, id, b.Builder.UIntConstant(4));
		uint word = b.Builder.Op(SpirvOp.ShiftRightLogical, b.Builder.UInt, address, b.Builder.UIntConstant(2));
		uint sum = 0;
		for (uint k = 0; k < 4; k++)
		{
			uint index = k == 0 ? word : b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, b.Builder.Op(SpirvOp.ShiftRightLogical, b.Builder.UInt, address, b.Builder.UIntConstant(2)), b.Builder.UIntConstant(k));
			uint value = b.Builder.Load(b.Builder.UInt, b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, raw, b.Builder.IntConstant(0), index));
			sum = k == 0 ? value : b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, sum, value);
		}
		b.Builder.Store(b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, raw, b.Builder.IntConstant(0), word), sum);
		byte[] code = kernel.End(function, 16, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Raw", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [16, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, Load4Source);

		using (Assert.Multiple())
		{
			await Assert.That(result.Text).Contains("_Raw.Load4(");
			// The word indices the loads no longer read are gone.
			await Assert.That(result.Text).DoesNotContain(">> 2u");
			await Assert.That(result.Text).DoesNotContain(" + 4u;");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string ChangedAddressSource = """
		RWByteAddressBuffer _Raw;
		RWStructuredBuffer<uint> _Out;
		[numthreads(16, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			uint address = id.x << 4;
			uint word = address >> 2;
			address = id.x << 5;
			_Out[id.x] = _Raw.Load(word << 2);
			_Out[id.x + 64u] = address;
		}
		""";

	[Test]
	public async Task ARawWordIndexKeepsItsOwnAddressWhenTheVariableItWasComputedFromChangesBeforeTheAccess()
	{
		// The shift reads the variable in place; the store after it changes the variable before the load reads the word.
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint raw = kernel.StorageBuffer("_Raw_origX0X", 0, 0, true);
		uint output = kernel.StorageBuffer("_Out_origX1X", 1, 1, true);
		uint function = kernel.Begin();
		uint variable = b.Builder.LocalVariable(b.Builder.UInt);
		uint id = kernel.LoadThreadIdX();
		b.Builder.Store(variable, b.Builder.Op(SpirvOp.ShiftLeftLogical, b.Builder.UInt, id, b.Builder.UIntConstant(4)));
		uint address = b.Builder.Load(b.Builder.UInt, variable);
		uint word = b.Builder.Op(SpirvOp.ShiftRightLogical, b.Builder.UInt, address, b.Builder.UIntConstant(2));
		b.Builder.Store(variable, b.Builder.Op(SpirvOp.ShiftLeftLogical, b.Builder.UInt, id, b.Builder.UIntConstant(5)));
		uint value = b.Builder.Load(b.Builder.UInt, b.Builder.Chain(SpirvStorageClass.Uniform, b.Builder.UInt, raw, b.Builder.IntConstant(0), word));
		b.Builder.Store(kernel.Word(output, id, 0), value);
		b.Builder.Store(kernel.Word(output, b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, id, b.Builder.UIntConstant(64)), 0), b.Builder.Load(b.Builder.UInt, variable));
		byte[] code = kernel.End(function, 16, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Raw", VulkanComputeKernels.ViewBinding(0), -1), ("_Out", VulkanComputeKernels.ViewBinding(1), -1)], ThreadGroupSize: [16, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, ChangedAddressSource);
		DxbcContainer original = DxbcContainer.Parse(ComputeRoundTrip.Compile(ChangedAddressSource, "CSMain", []));
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
			// The shift amounts show which address the load reads.
			await Assert.That(DescribeInstructions(recompiled)).IsEquivalentTo(DescribeInstructions(original), CollectionOrdering.Matching).Because(result.Text);
		}
	}

	private const string TextureAndImageSource = """
		Texture2D<float4> _Input;
		RWTexture2D<float4> _Result;
		[numthreads(8, 8, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			_Result[id.xy] = _Input.Load(int3(id.xy, 0));
		}
		""";

	[Test]
	public async Task AStorageImageIsWrittenAsItsViewWhenATextureHasTheSameRegisterNumber()
	{
		// The texture is t0 and the storage image u0.
		VulkanComputeKernels kernel = new();
		SpirvBuilder b = kernel.Builder;
		uint float4 = b.Vector(b.Float, 4);
		uint int2 = b.Vector(b.Int, 2);
		uint int3 = b.Vector(b.Int, 3);
		uint uint3 = b.Vector(b.UInt, 3);
		uint textureType = b.Image(b.Float, SpirvDim.Dim2D);
		uint sampledType = b.SampledImage(textureType);
		uint texture = b.Resource(sampledType, 0, 0);
		b.Name(texture, "_Input");
		uint imageType = b.NewId();
		b.RawType(SpirvOp.TypeImage, imageType, b.Float, (uint)SpirvDim.Dim2D, 0, 0, 0, 2, 1);
		uint image = b.Resource(imageType, 0, 1);
		b.Name(image, "_Result_origX0X");
		uint function = kernel.Begin();
		uint id = b.Load(uint3, kernel.ThreadId);
		uint coordinates = b.Op(SpirvOp.Bitcast, int2, b.Op(SpirvOp.VectorShuffle, b.Vector(b.UInt, 2), id, id, 0, 1));
		uint fetched = b.Op(SpirvOp.ImageFetch, float4, b.Op(SpirvOp.Image, textureType, b.Load(sampledType, texture)), coordinates, 2, b.IntConstant(0));
		b.Do(SpirvOp.ImageWrite, b.Load(imageType, image), coordinates, fetched);
		byte[] code = kernel.End(function, 8, 8, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Result", VulkanComputeKernels.ViewBinding(1), 2)], Textures: [("_Input", 0)], ThreadGroupSize: [8, 8, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = Decompile(program, TextureAndImageSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok).Because(result.Text);
			await Assert.That(result.Text).Contains("RWTexture2D<float4> _Result : register(u0);");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	[Test]
	public async Task NumWorkgroupsHasNoDirect3DEquivalentAndMakesTheKernelPartial()
	{
		VulkanComputeKernels kernel = new();
		SpirvBuilderAlias b = new(kernel);
		uint output = kernel.StorageBuffer("_Out_origX0X", 0, 1, true);
		uint groups = b.Builder.BuiltIn(SpirvStorageClass.Input, b.Builder.Vector(b.Builder.UInt, 3), SpirvBuiltIn.NumWorkgroups);
		kernel.Interface.Add(groups);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint count = b.Builder.Load(b.Builder.UInt, b.Builder.Chain(SpirvStorageClass.Input, b.Builder.UInt, groups, b.Builder.IntConstant(0)));
		b.Builder.Store(kernel.Word(output, id, 0), count);
		byte[] code = kernel.End(function, 1, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Out", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [1, 1, 1]);
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Groups", ComputeRenderer.Vulkan, ("CSMain", [program], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Partial);
			await Assert.That(result.Passes.Single().Reasons.Concat(result.Passes.Single().Variants.Single().Stages.Single().Reasons)).Contains("The NumWorkgroups input built-in is not supported.");
			await Assert.That(result.Text).Contains("// ERROR:");
		}
	}

	[Test]
	[Arguments(0x00010000, 1u, 0u)]
	[Arguments(0x00800000, 0u, 0u)]
	[Arguments(-2105540607, 0u, 1u)]
	[Arguments(0x02000003, 0u, 3u)]
	public async Task UnityVulkanKernelBindingsAreReadAsSetAndBinding(int index, uint set, uint binding)
	{
		int normalized = VulkanBindings.NormalizeComputeBinding(index);

		using (Assert.Multiple())
		{
			await Assert.That(VulkanBindings.GetSet(normalized)).IsEqualTo(set);
			await Assert.That(VulkanBindings.GetBinding(normalized)).IsEqualTo(binding);
		}
	}

	/// <summary>
	/// The opcode, operand kinds and immediate values of each instruction of a program, without its declarations.
	/// </summary>
	private static List<string> DescribeInstructions(DxbcContainer container)
	{
		return [.. container.Program.Instructions.Where(i => !i.IsDeclaration)
			.Select(i => $"{i.Opcode} {string.Join(", ", i.Operands.Select(o => $"{o.Type}({string.Join(' ', o.ImmediateBits)})"))}")];
	}

	/// <summary>
	/// Decompiles a Vulkan kernel, compiles it again and compares it with the Direct3D program of <paramref name="source"/>.
	/// </summary>
	internal static (ShaderDecompilationResult Result, ProgramMatch Match) Decompile(ComputeTestShaders.Program program, string source)
	{
		IComputeShader shader = ComputeTestShaders.Create(CreateCollection(), "Test", ComputeRenderer.Vulkan, ("CSMain", [program], []));
		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		DxbcContainer original = DxbcContainer.Parse(ComputeRoundTrip.Compile(source, "CSMain", []));
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(result.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));
		return (result, ProgramComparer.Compare(original, recompiled, ShaderRoundTrip.CreateParameters(original)));
	}

	internal static ProcessedAssetCollection CreateCollection()
	{
		return AssetCreator.CreateCollection(ComputeTestShaders.Version);
	}

	/// <summary>
	/// Shorthands for the SPIR-V the tests write.
	/// </summary>
	internal sealed class SpirvBuilderAlias(VulkanComputeKernels kernel)
	{
		public SpirvBuilder Builder => kernel.Builder;

		/// <summary>
		/// Writes a selection: the block runs when <paramref name="condition"/> is true.
		/// </summary>
		public void If(uint condition, Action body)
		{
			uint then = Builder.NewId();
			uint merge = Builder.NewId();
			Builder.Do(SpirvOp.SelectionMerge, merge, 0);
			Builder.Do(SpirvOp.BranchConditional, condition, then, merge);
			Builder.Label(then);
			body();
			Builder.Do(SpirvOp.Branch, merge);
			Builder.Label(merge);
		}

		/// <summary>
		/// A pointer to the word of element <paramref name="index"/> of HLSLcc's structured thread group memory.
		/// </summary>
		public uint GroupWord(uint memory, uint index)
		{
			return Builder.Chain(SpirvStorageClass.Workgroup, Builder.UInt, memory, index, Builder.IntConstant(0), Builder.IntConstant(0));
		}

		/// <summary>
		/// HLSLcc's counter buffer of a structured buffer: a block of one uint at a binding of set 0.
		/// </summary>
		public uint CounterBuffer(string name, uint binding)
		{
			uint block = Builder.Struct(Builder.UInt);
			Builder.MemberDecorate(block, 0, SpirvDecoration.Offset, 0);
			Builder.Decorate(block, SpirvDecoration.BufferBlock);
			Builder.Name(block, name);
			return Builder.Resource(block, 0, binding, SpirvStorageClass.Uniform);
		}

		/// <summary>
		/// A pointer to the count of a counter buffer.
		/// </summary>
		public uint CounterWord(uint counter)
		{
			return Builder.Chain(SpirvStorageClass.Uniform, Builder.UInt, counter, Builder.IntConstant(0));
		}
	}
}
