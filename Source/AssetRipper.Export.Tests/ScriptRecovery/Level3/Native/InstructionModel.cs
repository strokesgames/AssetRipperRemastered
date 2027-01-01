using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Executes a few instructions on terms, starting with an unknown value in every register, flag and place in memory, and then
/// computes the values for particular inputs.
/// </summary>
internal sealed class InstructionModel : INativeMemory
{
	private const int MemoryStart = 8;
	private const int MemoryRegister = 14;
	private const ulong CodeAddress = 0x1000;

	/// <summary>
	/// The status flags with their positions in the flags register.
	/// </summary>
	private static readonly (char Name, ulong Mask)[] Flags =
	[
		('C', HostProcessor.CarryFlag), ('P', HostProcessor.ParityFlag), ('Z', HostProcessor.ZeroFlag), ('S', HostProcessor.SignFlag), ('O', HostProcessor.OverflowFlag),
	];

	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly NativeState state;
	private readonly StackFrame memory = new(MemoryStart + HostProcessor.MemorySize);
	private readonly Term memoryAddress;
	private readonly List<(Term Leaf, Func<HostValues, UInt128> GetValue)> inputs = [];

	public InstructionModel(Action<Assembler> assemble)
	{
		state = new NativeState(terms, new StackFrame(MemoryStart));
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			int register = i;
			if (Register.RAX + i is not Register.RSP)
			{
				state.Write(Register.RAX + i, AddInput(64, v => v.General[register]));
			}
			state.Write(Register.XMM0 + i, AddInput(128, v => v.Vectors[register]));
		}
		memoryAddress = state.Read(Register.RAX + MemoryRegister);
		for (int i = 0; i < HostProcessor.MemorySize; i += 8)
		{
			int offset = i;
			memory.Initialize(MemoryStart + i, AddInput(64, v => BinaryPrimitives.ReadUInt64LittleEndian(v.Memory.AsSpan(offset))));
		}
		Term[] flags = [.. Flags.Select(f => AddInput(1, v => (v.Flags & f.Mask) != 0 ? 1u : 0u))];
		state.Flags = NativeFlags.Create(terms, flags[0], flags[2], flags[3], flags[4], flags[1]);

		Assembler assembler = new(64);
		assemble(assembler);
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), CodeAddress);
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(stream.ToArray()), CodeAddress);
		while (decoder.IP < CodeAddress + (ulong)stream.Length)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.Mnemonic is Mnemonic.Div or Mnemonic.Idiv)
			{
				X86DivisionSemantics.Execute(new InstructionContext(terms, state, this, instruction));
			}
			else
			{
				X86Semantics.Execute(terms, state, this, instruction);
			}
		}
	}

	/// <summary>
	/// Compares the values that the terms have for some inputs with those that a processor computed.
	/// </summary>
	/// <param name="before">The inputs.</param>
	/// <param name="after">The values after running the instructions.</param>
	/// <param name="isFloat">
	/// Whether two results that are not a number count as the same, because terms do not say which one it is.
	/// </param>
	/// <param name="undefinedFlags">Collects the names of the flags that are undefined for these inputs.</param>
	/// <returns>What is different, or null.</returns>
	public string? Compare(HostValues before, HostValues after, bool isFloat, ISet<char> undefinedFlags)
	{
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			Register general = Register.RAX + i;
			if (general is not (Register.RSP or Register.R14 or Register.R15) && CompareValue(before, state.Read(general), after.General[i], false) is { } difference)
			{
				return $"{general} {difference}";
			}
			if (CompareValue(before, state.Read(Register.XMM0 + i), after.Vectors[i], isFloat) is { } vectorDifference)
			{
				return $"{Register.XMM0 + i} {vectorDifference}";
			}
		}
		if (state.Read(Register.RSP) != terms.StackPointer())
		{
			return "the stack pointer changed";
		}
		for (int i = 0; i < HostProcessor.MemorySize; i += 8)
		{
			ulong expected = BinaryPrimitives.ReadUInt64LittleEndian(after.Memory.AsSpan(i));
			if (CompareValue(before, memory.Load(terms, MemoryStart + i, 8), expected, isFloat) is { } problem)
			{
				return $"memory at {i} {problem}";
			}
		}
		return CompareFlags(before, after, undefinedFlags);
	}

	public Term Load(NativeState current, ulong origin, Term address, int width)
	{
		return NativeState.GetStackOffset(address) is { } offset
			? current.Frame.Load(terms, offset, width / 8)
			: memory.Load(terms, GetMemoryOffset(address), width / 8);
	}

	public void Store(NativeState current, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is { } offset)
		{
			current.Frame.Store(offset, value);
		}
		else
		{
			memory.Store(GetMemoryOffset(address), value);
		}
	}

	private string? CompareFlags(HostValues before, HostValues after, ISet<char> undefinedFlags)
	{
		foreach ((char name, ulong mask) in Flags)
		{
			Term flag = name switch
			{
				'C' => state.Flags.Carry,
				'P' => state.Flags.Parity,
				'Z' => state.Flags.Zero,
				'S' => state.Flags.Sign,
				_ => state.Flags.Overflow,
			};
			if (!TryEvaluate(before, flag, out UInt128 value))
			{
				undefinedFlags.Add(name);
			}
			else if (value != ((after.Flags & mask) != 0 ? 1u : 0u))
			{
				return $"flag {name} is {value} from {flag}";
			}
		}
		return null;
	}

	private string? CompareValue(HostValues before, Term term, UInt128 expected, bool isFloat)
	{
		if (!TryEvaluate(before, term, out UInt128 value))
		{
			return $"is undefined: {term}";
		}
		return value == expected || (isFloat && AreSameNumbers(value, expected)) ? null : $"is {value:x} instead of {expected:x} from {term}";
	}

	/// <summary>
	/// Computes the value of a term, or returns false if it depends on something undefined.
	/// </summary>
	private bool TryEvaluate(HostValues before, Term term, out UInt128 value)
	{
		// What is undefined for one input may not matter for another one, so the value is computed with two different choices.
		value = Evaluate(before, term, UInt128.Zero);
		return !term.Contains(TermContents.Undefined) || value == Evaluate(before, term, UInt128.MaxValue);
	}

	private UInt128 Evaluate(HostValues before, Term term, UInt128 undefined)
	{
		Dictionary<Term, UInt128> values = inputs.ToDictionary(i => i.Leaf, i => i.GetValue(before));
		AddUndefined(term, undefined, values);
		return new TermEvaluator(values).Evaluate(term);
	}

	private static void AddUndefined(Term term, UInt128 undefined, Dictionary<Term, UInt128> values)
	{
		if (term.Kind is TermKind.Undefined)
		{
			values.TryAdd(term, undefined & TermEvaluator.Mask(term.Width));
		}
		else if (term.Contains(TermContents.Undefined))
		{
			foreach (Term argument in term.Arguments)
			{
				AddUndefined(argument, undefined, values);
			}
		}
	}

	/// <summary>
	/// Whether two vectors are equal except that some of their numbers are "not a number" in different ways.
	/// </summary>
	internal static bool AreSameNumbers(UInt128 a, UInt128 b)
	{
		return IsSameHalf((ulong)(a & ulong.MaxValue), (ulong)(b & ulong.MaxValue)) && IsSameHalf((ulong)(a >> 64), (ulong)(b >> 64));
	}

	private static bool IsSameHalf(ulong a, ulong b)
	{
		return a == b
			|| (double.IsNaN(BitConverter.UInt64BitsToDouble(a)) && double.IsNaN(BitConverter.UInt64BitsToDouble(b)))
			|| (IsSameSingle((uint)(a & uint.MaxValue), (uint)(b & uint.MaxValue)) && IsSameSingle((uint)(a >> 32), (uint)(b >> 32)));
	}

	private static bool IsSameSingle(uint a, uint b)
	{
		return a == b || (float.IsNaN(BitConverter.UInt32BitsToSingle(a)) && float.IsNaN(BitConverter.UInt32BitsToSingle(b)));
	}

	private int GetMemoryOffset(Term address)
	{
		Term offset = terms.Subtract(address, memoryAddress);
		return offset.IsConstant ? (int)offset.Value + MemoryStart : throw new InvalidOperationException($"The address {address} is not in the memory of the test.");
	}

	private Term AddInput(int width, Func<HostValues, UInt128> getValue)
	{
		Term leaf = terms.Symbol(0, inputs.Count, width, null);
		inputs.Add((leaf, getValue));
		return leaf;
	}
}
