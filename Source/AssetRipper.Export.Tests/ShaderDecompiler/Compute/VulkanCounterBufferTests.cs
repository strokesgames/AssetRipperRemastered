using AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;
using AssetRipper.ShaderDecompiler;
using AssetRipper.ShaderDecompiler.Compute;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.ShaderDecompiler.Vulkan;
using AssetRipper.SourceGenerated.Classes.ClassID_72;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles the counters of structured buffers in Vulkan kernels: when they become Append and Consume, and when they stay
/// <c>IncrementCounter</c> and <c>DecrementCounter</c> of a <c>RWStructuredBuffer</c>.
/// </summary>
/// <remarks>
/// A Vulkan counter buffer does not say which of the two the source declared, so the decompiled kernel must do exactly what the
/// program does: the recompiled kernels are compared with the Direct3D programs of the HLSL sources next to them.
/// </remarks>
internal class VulkanCounterBufferTests
{
	private const string PartialStoreSource = """
		struct Item
		{
			uint a;
			uint b;
		};
		RWStructuredBuffer<Item> _Items;
		[numthreads(32, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			uint i = _Items.IncrementCounter();
			_Items[i].a = id.x;
		}
		""";

	[Test]
	public async Task AStoreToPartOfTheElementAfterAnIncrementKeepsTheCounterOfTheBuffer()
	{
		// Append would write the whole element and so overwrite the word the program leaves alone.
		VulkanComputeKernels kernel = new();
		VulkanComputeKernelTests.SpirvBuilderAlias b = new(kernel);
		uint items = kernel.StorageBuffer("_Items_origX0X", 0, 2, true);
		uint counter = b.CounterBuffer("_Items_origX0X_counterBuf", 1);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint slot = b.Builder.Op(SpirvOp.AtomicIAdd, b.Builder.UInt, b.CounterWord(counter), b.Builder.UIntConstant(1), b.Builder.UIntConstant(0), b.Builder.UIntConstant(1));
		b.Builder.Store(kernel.Word(items, slot, 0), id);
		byte[] code = kernel.End(function, 32, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Items", VulkanComputeKernels.ViewBinding(0), -1), ("_Items_origX0X_counterBuf", VulkanComputeKernels.ViewBinding(1), -1)],
			ThreadGroupSize: [32, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = VulkanComputeKernelTests.Decompile(program, PartialStoreSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("RWStructuredBuffer<_Items_Element> _Items : register(u0);");
			await Assert.That(result.Text).Contains("_Items.IncrementCounter();");
			await Assert.That(result.Text).DoesNotContain("Append");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	private const string AppendAndReadSource = """
		struct Item
		{
			uint a;
			uint b;
		};
		RWStructuredBuffer<Item> _Items;
		RWStructuredBuffer<uint> _Out;
		[numthreads(32, 1, 1)]
		void CSAppend(uint3 id : SV_DispatchThreadID)
		{
			Item item;
			item.a = id.x;
			item.b = id.x * 2u;
			_Items[_Items.IncrementCounter()] = item;
		}
		[numthreads(32, 1, 1)]
		void CSRead(uint3 id : SV_DispatchThreadID)
		{
			_Out[id.x] = _Items[id.x].b;
		}
		""";

	[Test]
	public async Task AViewAnotherKernelReadsKeepsTheCounterInTheKernelThatIncrementsIt()
	{
		// The first kernel alone could be an append buffer's, but the kernels share the declaration, which the second kernel
		// indexes, so the source declared a RWStructuredBuffer.
		IComputeShader shader = ComputeTestShaders.Create(VulkanComputeKernelTests.CreateCollection(), "Shared", ComputeRenderer.Vulkan,
			("CSAppend", [AppendingKernel()], []), ("CSRead", [ReadingKernel()], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);
		ProgramMatch append = Compare(result.Text, "CSAppend", 0);
		ProgramMatch read = Compare(result.Text, "CSRead", 1);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).DoesNotContain(".Append(");
			await Assert.That(result.Text).DoesNotContain("AppendStructuredBuffer");
			await Assert.That(result.Text.Split("RWStructuredBuffer<_Items_Element> _Items : register(u0);").Length).IsEqualTo(2).Because(result.Text);
			await Assert.That(result.Text).Contains("_Items.IncrementCounter();");
			await ComputeRoundTrip.AssertSameProgram(append, result.Text);
			await ComputeRoundTrip.AssertSameProgram(read, result.Text);
		}
	}

	[Test]
	public async Task AKernelThatOnlyAppendsKeepsItsAppendNextToAKernelUsingAnotherView()
	{
		IComputeShader shader = ComputeTestShaders.Create(VulkanComputeKernelTests.CreateCollection(), "Separate", ComputeRenderer.Vulkan,
			("CSAppend", [AppendingKernel()], []), ("CSRead", [ReadingKernel("_Other")], []));

		ShaderDecompilationResult result = ComputeShaderDecompilation.Decompile(shader);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("AppendStructuredBuffer<_Items_Element> _Items : register(u0);");
			await Assert.That(result.Text).Contains("_Items.Append(append0);");
		}
	}

	private const string ConsumeSource = """
		struct Item
		{
			uint a;
			uint b;
		};
		ConsumeStructuredBuffer<Item> _Items;
		RWStructuredBuffer<uint> _Out;
		[numthreads(32, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID)
		{
			Item item = _Items.Consume();
			_Out[id.x] = item.a + item.b;
		}
		""";

	[Test]
	public async Task TheDecrementOfACounterBufferWhoseElementIsReadBecomesConsume()
	{
		// HLSLcc adds -1 to the counter and subtracts 1 from the count the addition returns.
		VulkanComputeKernels kernel = new();
		VulkanComputeKernelTests.SpirvBuilderAlias b = new(kernel);
		uint items = kernel.StorageBuffer("_Items_origX0X", 0, 2, true);
		uint counter = b.CounterBuffer("_Items_origX0X_counterBuf", 1);
		uint output = kernel.StorageBuffer("_Out_origX1X", 2, 1, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint original = b.Builder.Op(SpirvOp.AtomicIAdd, b.Builder.UInt, b.CounterWord(counter), b.Builder.UIntConstant(1), b.Builder.UIntConstant(0), b.Builder.UIntConstant(0xFFFFFFFF));
		uint slot = b.Builder.Op(SpirvOp.ISub, b.Builder.UInt, original, b.Builder.UIntConstant(1));
		uint first = b.Builder.Load(b.Builder.UInt, kernel.Word(items, slot, 0));
		uint second = b.Builder.Load(b.Builder.UInt, kernel.Word(items, slot, 1));
		b.Builder.Store(kernel.Word(output, id, 0), b.Builder.Op(SpirvOp.IAdd, b.Builder.UInt, first, second));
		byte[] code = kernel.End(function, 32, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [],
			[("_Items", VulkanComputeKernels.ViewBinding(0), -1), ("_Items_origX0X_counterBuf", VulkanComputeKernels.ViewBinding(1), -1), ("_Out", VulkanComputeKernels.ViewBinding(2), -1)],
			ThreadGroupSize: [32, 1, 1]);

		(ShaderDecompilationResult result, ProgramMatch match) = VulkanComputeKernelTests.Decompile(program, ConsumeSource);

		using (Assert.Multiple())
		{
			await Assert.That(result.Status).IsEqualTo(DecompilationStatus.Ok);
			await Assert.That(result.Text).Contains("ConsumeStructuredBuffer<_Items_Element> _Items : register(u0);");
			await Assert.That(result.Text).Contains(" = _Items.Consume();");
			await Assert.That(result.Text).DoesNotContain("DecrementCounter");
			await ComputeRoundTrip.AssertSameProgram(match, result.Text);
		}
	}

	/// <summary>
	/// The Vulkan program of <c>CSAppend</c> of <see cref="AppendAndReadSource"/>.
	/// </summary>
	private static ComputeTestShaders.Program AppendingKernel()
	{
		VulkanComputeKernels kernel = new();
		VulkanComputeKernelTests.SpirvBuilderAlias b = new(kernel);
		uint items = kernel.StorageBuffer("_Items_origX0X", 0, 2, true);
		uint counter = b.CounterBuffer("_Items_origX0X_counterBuf", 1);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint slot = b.Builder.Op(SpirvOp.AtomicIAdd, b.Builder.UInt, b.CounterWord(counter), b.Builder.UIntConstant(1), b.Builder.UIntConstant(0), b.Builder.UIntConstant(1));
		b.Builder.Store(kernel.Word(items, slot, 0), id);
		b.Builder.Store(kernel.Word(items, slot, 1), b.Builder.Op(SpirvOp.IMul, b.Builder.UInt, id, b.Builder.UIntConstant(2)));
		byte[] code = kernel.End(function, 32, 1, 1);
		return new ComputeTestShaders.Program(code, [""], [], [("_Items", VulkanComputeKernels.ViewBinding(0), -1), ("_Items_origX0X_counterBuf", VulkanComputeKernels.ViewBinding(1), -1)],
			ThreadGroupSize: [32, 1, 1]);
	}

	/// <summary>
	/// The Vulkan program of <c>CSRead</c> of <see cref="AppendAndReadSource"/>, reading the view <paramref name="source"/>.
	/// </summary>
	private static ComputeTestShaders.Program ReadingKernel(string source = "_Items")
	{
		VulkanComputeKernels kernel = new();
		uint items = kernel.StorageBuffer($"{source}_origX0X", 0, 2, true);
		uint output = kernel.StorageBuffer("_Out_origX1X", 1, 1, true);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint value = kernel.Builder.Load(kernel.Builder.UInt, kernel.Word(items, id, 1));
		kernel.Builder.Store(kernel.Word(output, id, 0), value);
		byte[] code = kernel.End(function, 32, 1, 1);
		return new ComputeTestShaders.Program(code, [""], [], [(source, VulkanComputeKernels.ViewBinding(0), -1), ("_Out", VulkanComputeKernels.ViewBinding(1), -1)],
			ThreadGroupSize: [32, 1, 1]);
	}

	/// <summary>
	/// Compiles kernel <paramref name="index"/> of the decompiled source and compares it with the Direct3D program of
	/// <see cref="AppendAndReadSource"/>.
	/// </summary>
	private static ProgramMatch Compare(string text, string kernel, int index)
	{
		DxbcContainer original = DxbcContainer.Parse(ComputeRoundTrip.Compile(AppendAndReadSource, kernel, []));
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(text, kernel, [$"{ComputeShaderWriter.KernelMacroPrefix}{index}"]));
		return ProgramComparer.Compare(original, recompiled, ShaderRoundTrip.CreateParameters(original));
	}
}
