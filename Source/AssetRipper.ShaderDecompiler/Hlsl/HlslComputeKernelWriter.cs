using AssetRipper.ShaderDecompiler.Usil;
using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// Writes a compute program as a kernel function: its thread group shared memory, the <c>[numthreads]</c> attribute and the
/// function with the thread ID parameters the program reads.
/// </summary>
/// <remarks>
/// The thread IDs keep the names of their DXBC registers (<c>vThreadID</c> and so on), so the body reads them directly.
/// Thread group memory is written next to the kernel, inside the kernel's own branch, because kernels of one file can give
/// the same register different sizes.
/// </remarks>
internal sealed class HlslComputeKernelWriter
{
	/// <summary>
	/// The semantics of the thread ID inputs, in parameter order.
	/// </summary>
	private static readonly (UsilOperandType Type, string HlslType, string Semantic)[] ThreadIds =
	[
		(UsilOperandType.InputThreadID, "uint3", "SV_DispatchThreadID"),
		(UsilOperandType.InputThreadGroupID, "uint3", "SV_GroupID"),
		(UsilOperandType.InputThreadIDInGroup, "uint3", "SV_GroupThreadID"),
		(UsilOperandType.InputThreadIDInGroupFlattened, "uint", "SV_GroupIndex"),
	];

	private readonly UShaderProgram program;
	private readonly string kernelName;
	private readonly IReadOnlyList<int> fallbackThreadGroupSize;

	/// <summary>
	/// Creates a writer for one kernel.
	/// </summary>
	/// <param name="program">The converted compute program.</param>
	/// <param name="kernelName">The kernel's name, which is the name of its function.</param>
	/// <param name="fallbackThreadGroupSize">The thread group size Unity recorded, used when the program declares none.</param>
	public HlslComputeKernelWriter(UShaderProgram program, string kernelName, IReadOnlyList<int> fallbackThreadGroupSize)
	{
		this.program = program;
		this.kernelName = kernelName;
		this.fallbackThreadGroupSize = fallbackThreadGroupSize;
	}

	/// <summary>
	/// Instructions the function writer had no output for.
	/// </summary>
	public List<string> Unhandled { get; } = [];

	/// <summary>
	/// Writes the thread group memory and the kernel function.
	/// </summary>
	public void Write(StringBuilder builder, int indent)
	{
		string tabs = new('\t', indent);
		foreach (UsilThreadGroupMemory memory in program.ThreadGroupMemory.Values.OrderBy(m => m.Register))
		{
			WriteThreadGroupMemory(builder, tabs, memory);
		}

		HashSet<UsilOperandType> used = GetUsedOperandTypes();
		List<string> parameters = [];
		foreach ((UsilOperandType type, string hlslType, string semantic) in ThreadIds)
		{
			if (used.Contains(type))
			{
				parameters.Add($"{hlslType} {HlslNamingUtils.GetSpecialInputOutputName(type)} : {semantic}");
			}
		}

		IReadOnlyList<int> size = program.ThreadGroupSize.Length == 3 ? program.ThreadGroupSize : fallbackThreadGroupSize;
		string numThreads = size.Count == 3
			? string.Join(", ", size.Select(s => Math.Max(s, 1).ToString(CultureInfo.InvariantCulture)))
			: "1, 1, 1";
		builder.Append(tabs).Append("[numthreads(").Append(numThreads).Append(")]\n");
		HlslFunctionInterface functionInterface = new($"void {kernelName}({string.Join(", ", parameters)})", "void", [], []);
		UShaderFunctionToHlsl writer = new(program, functionInterface, indent);
		builder.Append(writer.WriteFunction());
		Unhandled.AddRange(writer.UnhandledInstructions);
	}

	/// <summary>
	/// Writes an empty kernel for a variant whose program could not be converted.
	/// </summary>
	public static void WriteStub(StringBuilder builder, int indent, string kernelName, IReadOnlyList<int> threadGroupSize)
	{
		string tabs = new('\t', indent);
		string numThreads = threadGroupSize.Count == 3
			? string.Join(", ", threadGroupSize.Select(s => Math.Max(s, 1).ToString(CultureInfo.InvariantCulture)))
			: "1, 1, 1";
		builder.Append(tabs).Append("[numthreads(").Append(numThreads).Append(")]\n");
		builder.Append(tabs).Append("void ").Append(kernelName).Append("()\n");
		builder.Append(tabs).Append("{\n");
		builder.Append(tabs).Append("}\n");
	}

	private static void WriteThreadGroupMemory(StringBuilder builder, string tabs, UsilThreadGroupMemory memory)
	{
		string name = UsilThreadGroupMemory.GetName(memory.Register);
		string dwordType = memory.SignedElements ? "int" : "uint";
		string count = memory.Count.ToString(CultureInfo.InvariantCulture);
		if (memory.IsSingleDword)
		{
			builder.Append(tabs).Append("groupshared ").Append(dwordType).Append(' ').Append(name).Append(";\n");
			return;
		}
		if (memory.IsDwordArray)
		{
			builder.Append(tabs).Append("groupshared ").Append(dwordType).Append(' ').Append(name).Append('[').Append(count).Append("];\n");
			return;
		}
		// Raw memory is one struct of dwords, structured memory an array of element structs.
		string element = $"{name}_Element";
		int dwords = memory.IsRaw ? memory.Count : memory.DwordsPerElement;
		builder.Append(tabs).Append("struct ").Append(element).Append('\n');
		builder.Append(tabs).Append("{\n");
		builder.Append(tabs).Append('\t').Append(dwordType).Append(" data[").Append(dwords.ToString(CultureInfo.InvariantCulture)).Append("];\n");
		builder.Append(tabs).Append("};\n");
		builder.Append(tabs).Append("groupshared ").Append(element).Append(' ').Append(name);
		if (!memory.IsRaw)
		{
			builder.Append('[').Append(count).Append(']');
		}
		builder.Append(";\n");
	}

	private HashSet<UsilOperandType> GetUsedOperandTypes()
	{
		HashSet<UsilOperandType> used = [];
		foreach (UsilInstruction instruction in program.Instructions)
		{
			if (instruction.DestOperand is { } dest)
			{
				AddUsed(used, dest);
			}
			foreach (UsilOperand operand in instruction.SrcOperands)
			{
				AddUsed(used, operand);
			}
		}
		return used;
	}

	private static void AddUsed(HashSet<UsilOperandType> used, UsilOperand operand)
	{
		used.Add(operand.OperandType);
		if (operand.ArrayRelative is { } relative)
		{
			AddUsed(used, relative);
		}
		foreach (UsilOperand child in operand.Children)
		{
			AddUsed(used, child);
		}
	}
}
