using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The bits that a write barrier sets in a table of the garbage collector, as terms.
/// </summary>
/// <remarks>
/// The same class follows the runtime's own function and a copy of it inside a method. If both change the same places in the same
/// way for the address of a reference, the copy is a write barrier, however the compiler has arranged it.
/// </remarks>
internal sealed class WriteBarrierMarks
{
	private readonly TermFactory terms;
	private readonly List<(Term Address, Term Value)> marks = [];

	/// <summary>
	/// Whether no mark is set.
	/// </summary>
	public bool IsEmpty => marks.Count == 0;

	/// <summary>
	/// The places on the stack that the marks can be for.
	/// </summary>
	public IEnumerable<Term> StackAddresses => marks.Take(1).SelectMany(m => FindStackAddresses(m.Address));

	public WriteBarrierMarks(TermFactory terms)
	{
		this.terms = terms;
	}

	/// <summary>
	/// Whether a term is the address of something in a table of the binary. The place in the table can depend on another value.
	/// </summary>
	public static bool IsInTable(Term address)
	{
		return address.Kind is TermKind.Linear && address.Arguments.Any(a => a is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.LoadBias } });
	}

	/// <summary>
	/// The old value of a place in the table. It is the same whoever reads it.
	/// </summary>
	public Term Load(Term address, int width)
	{
		return terms.Runtime(new RuntimeValue(RuntimeValueKind.GlobalVariable, address), width);
	}

	/// <summary>
	/// Remembers a new value of a place in the table.
	/// </summary>
	public void Store(Term address, Term value)
	{
		marks.Add((address, value));
	}

	/// <summary>
	/// Executes the instructions that change a word of the table while other threads may do so too: an exchange if the word is still
	/// the one that was read, and the jump back if it is not.
	/// </summary>
	public bool TryExecute(NativeState state, INativeMemory memory, in Instruction instruction)
	{
		if (instruction is { Mnemonic: Mnemonic.Cmpxchg, HasLockPrefix: true, Op0Kind: OpKind.Memory })
		{
			InstructionContext context = new(terms, state, memory, instruction);
			Store(context.GetAddress(), context.Read(1));
			state.Write(Register.RAX, terms.Undefined(64));
			state.Flags = NativeFlags.CreateUndefined(terms);
			return true;
		}
		return marks.Count > 0 && instruction.Code is Code.Jne_rel8_64 or Code.Jne_rel32_64 && instruction.NearBranchTarget < instruction.IP;
	}

	private static IEnumerable<Term> FindStackAddresses(Term term)
	{
		return !term.Contains(TermContents.StackAddress) ? []
			: NativeState.GetStackOffset(term) is not null ? [term]
			: term.Arguments.SelectMany(FindStackAddresses).Distinct();
	}

	/// <summary>
	/// Whether the same places get the same values, and there is at least one.
	/// </summary>
	public bool IsSameAs(WriteBarrierMarks other)
	{
		return marks.Count > 0 && marks.SequenceEqual(other.marks);
	}
}
