using AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.ShaderDecompiler.Vulkan;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Decompiles the atomic operations of Vulkan kernels on thread group memory and compares the recompiled kernels with the
/// Direct3D programs of the same source.
/// </summary>
/// <remarks>
/// Each kernel clears its word of HLSLcc's structured thread group memory, <c>TGSM0[index].value[0]</c>, the shape of
/// <c>groupshared uint g_Values[64]</c>, does one atomic operation on it and stores the word afterwards, without which the
/// compiler removes an atomic operation whose result nothing reads. Besides the instructions, the operands of the atomic instruction must be of the same
/// kinds in the same order, which catches swapped compare and exchange values.
/// </remarks>
internal class VulkanGroupSharedAtomicTests
{
	private const string Template = """
		RWStructuredBuffer<uint> _Out;
		groupshared MEMORY g_Values[64];
		[numthreads(64, 1, 1)]
		void CSMain(uint3 id : SV_DispatchThreadID, uint index : SV_GroupIndex)
		{
			g_Values[index] = 0;
			GroupMemoryBarrierWithGroupSync();
			OPERATION
			GroupMemoryBarrierWithGroupSync();
			_Out[id.x + 64u] = asuint(g_Values[index]);
		}
		""";

	[Test]
	[Arguments("add")]
	[Arguments("subtract")]
	[Arguments("unsigned minimum")]
	[Arguments("unsigned maximum without result")]
	[Arguments("signed minimum")]
	[Arguments("signed maximum without result")]
	[Arguments("and")]
	[Arguments("or without result")]
	[Arguments("xor")]
	[Arguments("exchange")]
	[Arguments("exchange without result")]
	[Arguments("compare exchange")]
	[Arguments("compare store")]
	public async Task AnAtomicOperationOnThreadGroupMemoryRecompilesToTheDirect3DProgram(string operation)
	{
		(SpirvOp op, bool signed, bool used, string hlsl) = operation switch
		{
			"add" => (SpirvOp.AtomicIAdd, false, true, "uint original; InterlockedAdd(g_Values[index], id.x, original); _Out[id.x] = original;"),
			"subtract" => (SpirvOp.AtomicISub, false, true, "uint original; InterlockedAdd(g_Values[index], -id.x, original); _Out[id.x] = original;"),
			"unsigned minimum" => (SpirvOp.AtomicUMin, false, true, "uint original; InterlockedMin(g_Values[index], id.x, original); _Out[id.x] = original;"),
			"unsigned maximum without result" => (SpirvOp.AtomicUMax, false, false, "InterlockedMax(g_Values[index], id.x); _Out[id.x] = id.x;"),
			"signed minimum" => (SpirvOp.AtomicSMin, true, true, "int original; InterlockedMin(g_Values[index], asint(id.x), original); _Out[id.x] = asuint(original);"),
			"signed maximum without result" => (SpirvOp.AtomicSMax, true, false, "InterlockedMax(g_Values[index], asint(id.x)); _Out[id.x] = id.x;"),
			"and" => (SpirvOp.AtomicAnd, false, true, "uint original; InterlockedAnd(g_Values[index], id.x, original); _Out[id.x] = original;"),
			"or without result" => (SpirvOp.AtomicOr, false, false, "InterlockedOr(g_Values[index], id.x); _Out[id.x] = id.x;"),
			"xor" => (SpirvOp.AtomicXor, false, true, "uint original; InterlockedXor(g_Values[index], id.x, original); _Out[id.x] = original;"),
			"exchange" => (SpirvOp.AtomicExchange, false, true, "uint original; InterlockedExchange(g_Values[index], id.x, original); _Out[id.x] = original;"),
			"exchange without result" => (SpirvOp.AtomicExchange, false, false, "uint original; InterlockedExchange(g_Values[index], id.x, original); _Out[id.x] = id.x;"),
			"compare exchange" => (SpirvOp.AtomicCompareExchange, false, true, "uint original; InterlockedCompareExchange(g_Values[index], 5u, id.x, original); _Out[id.x] = original;"),
			"compare store" => (SpirvOp.AtomicCompareExchange, false, false, "InterlockedCompareStore(g_Values[index], 5u, id.x); _Out[id.x] = id.x;"),
			_ => throw new ArgumentOutOfRangeException(nameof(operation)),
		};
		string source = Template.Replace("MEMORY", signed ? "int" : "uint", StringComparison.Ordinal).Replace("OPERATION", hlsl, StringComparison.Ordinal);

		VulkanComputeKernels kernel = new();
		VulkanComputeKernelTests.SpirvBuilderAlias b = new(kernel);
		SpirvBuilder builder = b.Builder;
		uint output = kernel.StorageBuffer("_Out_origX0X", 0, 1, true);
		uint element = builder.Struct(builder.Array(builder.UInt, 1));
		uint memory = builder.Variable(SpirvStorageClass.Workgroup, builder.Array(element, 64));
		builder.Name(memory, "TGSM0");
		uint groupIndex = builder.BuiltIn(SpirvStorageClass.Input, builder.UInt, SpirvBuiltIn.LocalInvocationIndex);
		kernel.Interface.Add(groupIndex);
		uint function = kernel.Begin();
		uint id = kernel.LoadThreadIdX();
		uint index = builder.Load(builder.UInt, groupIndex);
		builder.Store(b.GroupWord(memory, index), builder.UIntConstant(0));
		// HLSLcc writes the sync as memoryBarrierShared() and barrier().
		builder.Do(SpirvOp.MemoryBarrier, builder.UIntConstant(2), builder.UIntConstant(0x108));
		builder.Do(SpirvOp.ControlBarrier, builder.UIntConstant(2), builder.UIntConstant(2), builder.UIntConstant(0x108));
		uint pointer = b.GroupWord(memory, index);
		uint scope = builder.UIntConstant(2);
		uint semantics = builder.UIntConstant(0);
		uint result = op == SpirvOp.AtomicCompareExchange
			? builder.Op(op, builder.UInt, pointer, scope, semantics, semantics, id, builder.UIntConstant(5))
			: builder.Op(op, builder.UInt, pointer, scope, semantics, id);
		builder.Store(kernel.Word(output, id, 0), used ? result : id);
		builder.Do(SpirvOp.MemoryBarrier, builder.UIntConstant(2), builder.UIntConstant(0x108));
		builder.Do(SpirvOp.ControlBarrier, builder.UIntConstant(2), builder.UIntConstant(2), builder.UIntConstant(0x108));
		uint word = builder.Load(builder.UInt, b.GroupWord(memory, index));
		builder.Store(kernel.Word(output, builder.Op(SpirvOp.IAdd, builder.UInt, id, builder.UIntConstant(64)), 0), word);
		byte[] code = kernel.End(function, 64, 1, 1);
		ComputeTestShaders.Program program = new(code, [""], [], [("_Out", VulkanComputeKernels.ViewBinding(0), -1)], ThreadGroupSize: [64, 1, 1]);

		(ShaderDecompilationResult decompiled, ProgramMatch match) = VulkanComputeKernelTests.Decompile(program, source);
		DxbcContainer original = DxbcContainer.Parse(ComputeRoundTrip.Compile(source, "CSMain", []));
		DxbcContainer recompiled = DxbcContainer.Parse(ComputeRoundTrip.Compile(decompiled.Text, "CSMain", ["DECOMPILED_KERNEL_0"]));

		using (Assert.Multiple())
		{
			await Assert.That(decompiled.Status).IsEqualTo(DecompilationStatus.Ok).Because(decompiled.Text);
			await ComputeRoundTrip.AssertSameProgram(match, decompiled.Text);
			await Assert.That(DescribeAtomic(recompiled)).IsEqualTo(DescribeAtomic(original)).Because(decompiled.Text);
		}
	}

	/// <summary>
	/// The opcode and operand kinds of the program's atomic instruction.
	/// </summary>
	private static string DescribeAtomic(DxbcContainer container)
	{
		ShdrInstruction atomic = container.Program.Instructions.Single(i => i.Opcode.ToString().Contains("atomic", StringComparison.Ordinal));
		return $"{atomic.Opcode} {string.Join(", ", atomic.Operands.Select(o => o.Type))}";
	}
}
