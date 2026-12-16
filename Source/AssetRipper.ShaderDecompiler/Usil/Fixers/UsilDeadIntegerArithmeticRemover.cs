using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Removes the integer additions, subtractions and shifts whose results nothing reads, and numbers the temporary registers
/// that remain from 0 again.
/// </summary>
/// <remarks>
/// <para>
/// Converters that rebuild a value from an earlier one leave the computation they replaced behind: a raw access of a Vulkan
/// kernel reads its byte address instead of the word index HLSLcc computed from it, and the word loads that
/// <see cref="UsilRawLoadMerger"/> merges leave their address sums. The Direct3D compiler removes such code, so the program
/// does not change, but the source would show every one of them.
/// </para>
/// <para>
/// The reaching definitions prove that no instruction reads a removed result. Integer arithmetic has no side effects, so
/// removing it keeps the program's behavior; a removal can leave other results unread, so the pass repeats until nothing
/// changes. Programs whose control flow the analysis cannot follow, or with conditional jumps, are left alone.
/// </para>
/// </remarks>
internal static partial class UsilDeadIntegerArithmeticRemover
{
	private const int MaxPasses = 16;

	/// <summary>
	/// Removes the unread integer arithmetic of <paramref name="program"/>.
	/// </summary>
	/// <returns>The number of removed instructions.</returns>
	public static int Apply(UShaderProgram program)
	{
		List<UsilInstruction> instructions = program.Instructions;
		if (instructions.Any(i => i.InstructionType is UsilInstructionType.Break or UsilInstructionType.Continue or UsilInstructionType.Return && i.SrcOperands.Count > 0))
		{
			return 0;
		}
		int removed = 0;
		for (int pass = 0; pass < MaxPasses; pass++)
		{
			if (UsilReachingDefinitions.Analyze(instructions) is not { } definitions)
			{
				break;
			}
			HashSet<int> read = [.. definitions.Uses.Values.SelectMany(lanes => lanes).SelectMany(lane => lane)];
			List<int> dead = [];
			for (int i = 0; i < instructions.Count; i++)
			{
				UsilInstruction instruction = instructions[i];
				if (IsRemovable(instruction) && !instruction.DestOperand!.Mask.Any(c => read.Contains(UsilReachingDefinitions.GetDefinition(i, c))))
				{
					dead.Add(i);
				}
			}
			if (dead.Count == 0)
			{
				break;
			}
			for (int k = dead.Count - 1; k >= 0; k--)
			{
				instructions.RemoveAt(dead[k]);
			}
			removed += dead.Count;
		}
		if (removed > 0)
		{
			CompactTemporaries(program);
		}
		return removed;
	}

	private static bool IsRemovable(UsilInstruction instruction)
	{
		return instruction.InstructionType is UsilInstructionType.Add or UsilInstructionType.Subtract or UsilInstructionType.ShiftLeft or UsilInstructionType.ShiftRight
			&& instruction.IsIntVariant && !instruction.Saturate && !instruction.Commented
			&& instruction.DestOperand is { OperandType: UsilOperandType.TempRegister, ArrayRelative: null, Mask.Length: > 0 };
	}

	/// <summary>
	/// Numbers the temporary registers the instructions use from 0 in the order they first appear, and declares as many.
	/// </summary>
	/// <remarks>
	/// Only programs whose temporary register declarations are exactly <c>tmp0</c> to <c>tmpN</c>, which the converters write,
	/// are renumbered; each operand is renumbered once, even where instructions share it.
	/// </remarks>
	private static void CompactTemporaries(UShaderProgram program)
	{
		string prefix = UsilOperand.GetTypeShortForm(UsilOperandType.TempRegister);
		List<UsilLocal> temporaries = [.. program.Locals.Where(l => IsTemporaryLocal(l, prefix))];
		HashSet<int> declared = [.. temporaries.Select(l => int.Parse(l.Name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture))];
		if (declared.Count != temporaries.Count || declared.Count == 0 || declared.Max() != declared.Count - 1)
		{
			return;
		}
		Dictionary<int, int> map = [];
		HashSet<UsilOperand> visited = new(ReferenceEqualityComparer.Instance);
		List<UsilOperand> operands = [];
		foreach (UsilInstruction instruction in program.Instructions)
		{
			foreach (UsilOperand? operand in instruction.SrcOperands.Prepend(instruction.DestOperand))
			{
				if (operand is not null)
				{
					Collect(operand, visited, operands);
				}
			}
		}
		foreach (UsilOperand operand in operands)
		{
			if (!declared.Contains(operand.RegisterIndex))
			{
				return;
			}
			map.TryAdd(operand.RegisterIndex, map.Count);
		}
		foreach (UsilOperand operand in operands)
		{
			operand.RegisterIndex = map[operand.RegisterIndex];
		}
		int first = program.Locals.IndexOf(temporaries[0]);
		program.Locals.RemoveAll(l => IsTemporaryLocal(l, prefix));
		for (int i = 0; i < map.Count; i++)
		{
			program.Locals.Insert(Math.Min(first + i, program.Locals.Count), new UsilLocal("float4", prefix + i.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4));
		}
	}

	/// <summary>
	/// Adds <paramref name="operand"/> and the operands nested in it that name temporary registers, each once.
	/// </summary>
	private static void Collect(UsilOperand operand, HashSet<UsilOperand> visited, List<UsilOperand> operands)
	{
		if (!visited.Add(operand))
		{
			return;
		}
		if (operand.OperandType == UsilOperandType.TempRegister)
		{
			operands.Add(operand);
		}
		if (operand.ArrayRelative is { } relative)
		{
			Collect(relative, visited, operands);
		}
		foreach (UsilOperand child in operand.Children)
		{
			Collect(child, visited, operands);
		}
	}

	private static bool IsTemporaryLocal(UsilLocal local, string prefix)
	{
		return !local.IsArray && local.UsilType == UsilLocalType.Vector4 && string.Equals(local.Type, "float4", StringComparison.Ordinal)
			&& local.Name.StartsWith(prefix, StringComparison.Ordinal) && Digits().IsMatch(local.Name.AsSpan(prefix.Length));
	}

	[GeneratedRegex(@"^[0-9]+$", RegexOptions.CultureInvariant)]
	private static partial Regex Digits();
}
