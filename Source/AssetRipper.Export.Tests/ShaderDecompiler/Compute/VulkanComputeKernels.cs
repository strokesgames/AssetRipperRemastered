using AssetRipper.Export.Tests.ShaderDecompiler.Vulkan;
using AssetRipper.ShaderDecompiler.Vulkan;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Builds Vulkan compute kernels in the shapes HLSLcc writes them: storage buffers of word structs in a <c>BufferBlock</c>,
/// constant buffers in descriptor set 1, views renamed with their DXBC register (<c>_origX&lt;n&gt;X</c>), thread group memory
/// <c>TGSM&lt;n&gt;</c> and the counter buffers of structured buffers.
/// </summary>
internal sealed class VulkanComputeKernels
{
	private readonly SpirvBuilder builder = new();

	/// <summary>
	/// Starts a kernel.
	/// </summary>
	public VulkanComputeKernels()
	{
		ThreadId = builder.BuiltIn(SpirvStorageClass.Input, builder.Vector(builder.UInt, 3), SpirvBuiltIn.GlobalInvocationId);
	}

	/// <summary>
	/// The builder of the module.
	/// </summary>
	public SpirvBuilder Builder => builder;

	/// <summary>
	/// The <c>gl_GlobalInvocationID</c> input.
	/// </summary>
	public uint ThreadId { get; }

	/// <summary>
	/// The inputs of the entry point besides the dispatch thread ID.
	/// </summary>
	public List<uint> Interface { get; } = [];

	/// <summary>
	/// Declares a storage buffer of structs of <paramref name="words"/> words at a binding of set 0, as HLSLcc declares
	/// structured buffers (and a byte address buffer when <paramref name="words"/> is 0: a runtime array of words).
	/// </summary>
	public uint StorageBuffer(string name, uint binding, int words, bool writable)
	{
		uint element;
		int stride;
		if (words == 0)
		{
			element = builder.UInt;
			stride = 4;
		}
		else
		{
			uint array = builder.Array(builder.UInt, words, 4);
			element = builder.Struct(array);
			builder.MemberDecorate(element, 0, SpirvDecoration.Offset, 0);
			builder.Name(element, $"{name}_type");
			stride = 4 * words;
		}
		uint runtime = builder.NewId();
		builder.RawType(SpirvOp.TypeRuntimeArray, runtime, element);
		builder.Decorate(runtime, SpirvDecoration.ArrayStride, (uint)stride);
		uint block = builder.Struct(runtime);
		builder.MemberDecorate(block, 0, SpirvDecoration.Offset, 0);
		if (!writable)
		{
			builder.MemberDecorate(block, 0, SpirvDecoration.NonWritable);
		}
		builder.Decorate(block, SpirvDecoration.BufferBlock);
		builder.Name(block, name);
		return builder.Resource(block, 0, binding, SpirvStorageClass.Uniform);
	}

	/// <summary>
	/// Declares the kernel's globals, one uint member at each offset, as the block at set 1, binding 0.
	/// </summary>
	public uint Globals(params int[] offsets)
	{
		(uint variable, uint type) = builder.UniformBlock(1, 0, [.. offsets.Select(o => (builder.UInt, o))]);
		builder.Name(type, "CGlobals");
		return variable;
	}

	/// <summary>
	/// Loads <c>gl_GlobalInvocationID.x</c>.
	/// </summary>
	public uint LoadThreadIdX()
	{
		return builder.Load(builder.UInt, builder.Chain(SpirvStorageClass.Input, builder.UInt, ThreadId, builder.IntConstant(0)));
	}

	/// <summary>
	/// A pointer to word <paramref name="word"/> of element <paramref name="element"/> of a storage buffer of word structs.
	/// </summary>
	public uint Word(uint buffer, uint element, int word)
	{
		return builder.Chain(SpirvStorageClass.Uniform, builder.UInt, buffer, builder.IntConstant(0), element, builder.IntConstant(0), builder.IntConstant(word));
	}

	/// <summary>
	/// Starts the entry function.
	/// </summary>
	public uint Begin()
	{
		(uint function, _) = builder.BeginFunction(builder.Void);
		return function;
	}

	/// <summary>
	/// Ends the entry function and declares it as the compute entry point with a thread group size.
	/// </summary>
	public byte[] End(uint function, uint x, uint y, uint z)
	{
		builder.Do(SpirvOp.Return);
		builder.EndFunction();
		builder.EntryPoint(SpirvExecutionModel.GLCompute, function, [ThreadId, .. Interface]);
		builder.ExecutionMode(function, 17, x, y, z);
		return builder.BuildBytes();
	}

	/// <summary>
	/// Unity's binding number of a view of a Vulkan kernel at a binding of set 0.
	/// </summary>
	public static int ViewBinding(int binding)
	{
		return 0x02000000 | binding;
	}

	/// <summary>
	/// Unity's binding number of the kernel's globals: set 1, binding 0.
	/// </summary>
	public const int GlobalsBinding = 0x10000;
}
