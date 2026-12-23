using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A copy of the runtime's write barrier inside a method.
/// </summary>
/// <remarks>
/// It must set exactly the marks that the original would set for one of the references that the method has just stored. For a place on
/// the stack any address is good, as it is for a call of the barrier, see <see cref="ManagedMemory.CanHaveBarrier"/>.
/// <para>
/// If two ways store something in the same field, compilers write one barrier for both behind them. That block does not know what the ways
/// have stored, so there the marks can be for any field whose address is in a register. They mean nothing to the method, whatever the field.
/// </para>
/// </remarks>
internal sealed class WriteBarrierCopy : RuntimeRegion
{
	/// <summary>
	/// How many of the last stored references are considered. The barrier usually comes right behind the store. If a large structure is
	/// copied, only the first reference in it has one.
	/// </summary>
	private const int MaximumCandidates = 64;

	private readonly WriteBarrierCode original;
	private readonly WriteBarrierMarks marks;
	private readonly IEnumerable<Term> earlier;

	/// <summary>
	/// The address of the field that the marks are for, if other blocks have stored something there, or null.
	/// </summary>
	public Term? Marked { get; private set; }

	protected override string Name => "write barrier";

	protected override bool IsComplete => Memory.StoredReferences.TakeLast(MaximumCandidates).Reverse().Concat(marks.StackAddresses).Any(HasMarks)
		|| (Marked = earlier.FirstOrDefault(HasMarks)) is not null;

	/// <summary>
	/// Creates a copy.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method, which knows the stored references.</param>
	/// <param name="original">The code that should have been copied.</param>
	/// <param name="earlier">The addresses of the fields to which the ways into the block can have stored something.</param>
	public WriteBarrierCopy(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, WriteBarrierCode original, IEnumerable<Term> earlier)
		: base(services, terms, graph, memory)
	{
		this.earlier = earlier;
		this.original = original;
		marks = new WriteBarrierMarks(terms);
	}

	private bool HasMarks(Term address)
	{
		return original.GetMarks(Services, Terms, address).IsSameAs(marks);
	}

	public override Term Load(NativeState state, ulong origin, Term address, int width)
	{
		return WriteBarrierMarks.IsInTable(address) && RuntimeValue.GetImageAddress(address) is null ? marks.Load(address, width) : base.Load(state, origin, address, width);
	}

	protected override bool TryStore(Term address, Term value)
	{
		if (!WriteBarrierMarks.IsInTable(address))
		{
			return false;
		}
		marks.Store(address, value);
		return true;
	}

	protected override bool TryExecute(NativeState state, NativeInstruction instruction)
	{
		return instruction is X86Instruction x86 && marks.TryExecute(state, this, x86.Value);
	}
}
