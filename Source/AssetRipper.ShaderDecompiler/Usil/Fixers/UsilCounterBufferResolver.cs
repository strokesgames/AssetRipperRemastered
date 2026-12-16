using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Usil.Fixers;

/// <summary>
/// Turns the counter instructions of a converted program into Append and Consume where the program uses a structured view
/// as an append or consume buffer.
/// </summary>
/// <remarks>
/// <para>
/// <c>Append(value)</c> compiles to an increment of the view's counter, which returns the index of a new element, followed by
/// stores of the value to that element; <c>Consume()</c> to a decrement followed by loads. HLSL cannot address the elements of
/// those buffers, so when the counter's result is used by nothing but the stores (or loads) of one element in the same block,
/// they become writes to (or reads from) a local element, and the counter instruction the Append or Consume call. The reaching
/// definitions prove it. This is the analysis the DXBC converter makes for its programs, for converters whose source does not
/// say which views are append or consume buffers, such as SPIR-V, where the counter is a storage buffer of its own.
/// </para>
/// <para>
/// A view whose counter is used otherwise, or which is also read, written or changed outside such groups, stays a
/// <c>RWStructuredBuffer</c> with <c>IncrementCounter</c> and <c>DecrementCounter</c>, which does the same in the program.
/// So does a view whose increments are followed by stores to only part of the element: <c>Append</c> writes every word of the
/// element, so it would overwrite the words the program leaves alone, and only a <c>RWStructuredBuffer</c> compiles to such a
/// program.
/// </para>
/// <para>
/// A decrement whose count the program first adds 1 to and then subtracts 1 from, which is how a decrement is written where the
/// atomic operation returns the count before the change, is folded first, see <see cref="UsilCounterDecrementFolder"/>.
/// </para>
/// </remarks>
internal static class UsilCounterBufferResolver
{
	/// <summary>
	/// Resolves the counter instructions of <paramref name="program"/>, keeping the views in <paramref name="plainViews"/>
	/// <c>RWStructuredBuffer</c>s.
	/// </summary>
	/// <param name="program">The program.</param>
	/// <param name="plainViews">The u# registers of the views that other programs with the same declarations use other than as
	/// append or consume buffers, see <see cref="Compute.ComputeCounterBufferConsensus"/>.</param>
	public static void Resolve(UShaderProgram program, IReadOnlySet<int> plainViews)
	{
		List<UsilInstruction> instructions = program.Instructions;
		if (!instructions.Any(i => i.InstructionType is UsilInstructionType.IncrementCounter or UsilInstructionType.DecrementCounter))
		{
			return;
		}
		UsilCounterDecrementFolder.Apply(instructions);
		List<UsilInstruction> counters = instructions.Where(i => i.InstructionType is UsilInstructionType.IncrementCounter or UsilInstructionType.DecrementCounter).ToList();
		UsilReachingDefinitions? definitions = UsilReachingDefinitions.Analyze(instructions);
		Dictionary<int, bool> groupable = [];
		List<(UsilInstruction Counter, List<UsilInstruction> Members)> groups = [];
		foreach (UsilInstruction counter in counters)
		{
			int register = counter.SrcOperands[0].RegisterIndex;
			if (!program.Uavs.TryGetValue(register, out UsilResource? view) || view.Type != UsilResourceType.StructuredBuffer)
			{
				continue;
			}
			List<UsilInstruction>? members = definitions is null || plainViews.Contains(register) ? null : FindGroup(instructions, counter, definitions, view.Stride);
			groups.Add((counter, members ?? []));
			groupable[register] = groupable.GetValueOrDefault(register, true) && members is { Count: > 0 };
		}

		// An append or consume buffer has no other accesses: every structured access of the view must belong to a group.
		HashSet<UsilInstruction> grouped = [.. groups.SelectMany(g => g.Members)];
		foreach (UsilInstruction instruction in instructions)
		{
			if (instruction.InstructionType is UsilInstructionType.StoreStructured or UsilInstructionType.LoadResourceStructured or UsilInstructionType.AtomicOperation
				or UsilInstructionType.UavAtomic or UsilInstructionType.BufferInfo && !grouped.Contains(instruction))
			{
				foreach (UsilOperand operand in instruction.SrcOperands.Where(o => o.OperandType == UsilOperandType.UavRegister))
				{
					if (groupable.ContainsKey(operand.RegisterIndex))
					{
						groupable[operand.RegisterIndex] = false;
					}
				}
			}
		}
		foreach (int register in groupable.Keys.ToList())
		{
			// A view is either appended to or consumed from.
			if (groups.Where(g => g.Counter.SrcOperands[0].RegisterIndex == register).Select(g => g.Counter.InstructionType).Distinct().Count() != 1)
			{
				groupable[register] = false;
			}
		}

		int appendCount = 0;
		int consumeCount = 0;
		foreach ((UsilInstruction counter, List<UsilInstruction> members) in groups)
		{
			int register = counter.SrcOperands[0].RegisterIndex;
			UsilResource view = program.Uavs[register];
			if (!groupable.GetValueOrDefault(register))
			{
				program.Uavs[register] = view with { HasCounter = true };
				continue;
			}
			bool append = counter.InstructionType == UsilInstructionType.IncrementCounter;
			string local = append
				? string.Create(CultureInfo.InvariantCulture, $"append{appendCount++}")
				: string.Create(CultureInfo.InvariantCulture, $"consume{consumeCount++}");
			program.Uavs[register] = view with { CounterBufferKind = append ? UsilCounterBufferKind.Append : UsilCounterBufferKind.Consume };
			counter.InstructionType = append ? UsilInstructionType.AppendElement : UsilInstructionType.ConsumeStructured;
			counter.DestOperand = null;
			counter.ElementLocal = local;
			foreach (UsilInstruction member in members)
			{
				member.ElementLocal = local;
			}
			if (append)
			{
				UsilInstruction appendCall = new();
				appendCall.InstructionType = UsilInstructionType.AppendStructured;
				appendCall.SrcOperands.Add(new UsilOperand(counter.SrcOperands[0]));
				appendCall.ElementLocal = local;
				instructions.Insert(instructions.IndexOf(members[^1]) + 1, appendCall);
			}
		}
	}

	/// <summary>
	/// Finds the stores (after an increment) or loads (after a decrement) of the view that use the counter's result as their
	/// element index, in the same block.
	/// </summary>
	/// <param name="instructions">The instructions of the program.</param>
	/// <param name="counter">The counter instruction.</param>
	/// <param name="definitions">The reaching definitions of <paramref name="instructions"/>.</param>
	/// <param name="stride">The element size of the view in bytes.</param>
	/// <returns>The group, or null when the result is used by anything else, or when the stores after an increment do not write
	/// every word of the element.</returns>
	private static List<UsilInstruction>? FindGroup(List<UsilInstruction> instructions, UsilInstruction counter, UsilReachingDefinitions definitions, int stride)
	{
		if (counter.DestOperand is not { OperandType: UsilOperandType.TempRegister, Mask.Length: 1 } dest)
		{
			return null;
		}
		int counterIndex = instructions.IndexOf(counter);
		int definition = UsilReachingDefinitions.GetDefinition(counterIndex, dest.Mask[0]);
		UsilInstructionType memberType = counter.InstructionType == UsilInstructionType.IncrementCounter ? UsilInstructionType.StoreStructured : UsilInstructionType.LoadResourceStructured;
		int view = counter.SrcOperands[0].RegisterIndex;

		List<UsilInstruction> members = [];
		HashSet<UsilOperand> memberIndices = new(ReferenceEqualityComparer.Instance);
		for (int i = counterIndex + 1; i < instructions.Count; i++)
		{
			UsilInstruction instruction = instructions[i];
			if (IsBlockBoundary(instruction.InstructionType))
			{
				break;
			}
			if (instruction.InstructionType != memberType)
			{
				continue;
			}
			bool store = memberType == UsilInstructionType.StoreStructured;
			UsilOperand buffer = store ? instruction.SrcOperands[0] : instruction.SrcOperands[2];
			UsilOperand index = store ? instruction.SrcOperands[1] : instruction.SrcOperands[0];
			if (buffer.OperandType == UsilOperandType.UavRegister && buffer.RegisterIndex == view
				&& index is { OperandType: UsilOperandType.TempRegister, Negative: false, AbsoluteValue: false, Mask.Length: 1 }
				&& definitions.Uses.TryGetValue(index, out HashSet<int>[]? reaching) && reaching[0].Count == 1 && reaching[0].Contains(definition))
			{
				members.Add(instruction);
				memberIndices.Add(index);
			}
		}
		if (members.Count == 0)
		{
			return null;
		}
		// Every read of the result must be a member's index.
		foreach ((UsilOperand operand, HashSet<int>[] lanes) in definitions.Uses)
		{
			if (lanes.Any(l => l.Contains(definition)) && !memberIndices.Contains(operand))
			{
				return null;
			}
		}
		if (memberType == UsilInstructionType.StoreStructured && !WritesEveryWord(members, stride))
		{
			return null;
		}
		return members;
	}

	/// <summary>
	/// Whether <paramref name="stores"/> write every word of an element of <paramref name="stride"/> bytes, at constant offsets.
	/// </summary>
	private static bool WritesEveryWord(List<UsilInstruction> stores, int stride)
	{
		if (stride <= 0 || stride % 4 != 0)
		{
			return false;
		}
		int wordCount = stride / 4;
		HashSet<int> words = [];
		foreach (UsilInstruction store in stores)
		{
			// Source order: buffer (its mask holds the written words, counted from the byte offset), element index, byte offset, value.
			if (store.SrcOperands[2] is not { OperandType: UsilOperandType.ImmediateInt, ImmInt: [int offset, ..] } || offset < 0 || offset % 4 != 0)
			{
				return false;
			}
			foreach (int component in store.SrcOperands[0].Mask)
			{
				words.Add(offset / 4 + (component & 3));
			}
		}
		return words.Count == wordCount && words.All(w => w < wordCount);
	}

	/// <summary>
	/// Whether an instruction ends the block that a counter group must stay in.
	/// </summary>
	internal static bool IsBlockBoundary(UsilInstructionType type)
	{
		return type is UsilInstructionType.IfTrue or UsilInstructionType.IfFalse or UsilInstructionType.Else or UsilInstructionType.EndIf
			or UsilInstructionType.Loop or UsilInstructionType.EndLoop or UsilInstructionType.Break or UsilInstructionType.Continue
			or UsilInstructionType.Return or UsilInstructionType.Switch or UsilInstructionType.Case or UsilInstructionType.Default
			or UsilInstructionType.EndSwitch or UsilInstructionType.Discard;
	}
}
