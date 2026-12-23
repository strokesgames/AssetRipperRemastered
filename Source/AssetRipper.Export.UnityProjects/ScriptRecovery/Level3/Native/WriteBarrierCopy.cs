using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A copy of the runtime's write barrier inside a method.
/// </summary>
/// <remarks>
/// It must set exactly the marks that the original would set for one of the references that the method has just stored.
/// </remarks>
internal sealed class WriteBarrierCopy : RuntimeRegion
{
	/// <summary>
	/// How many of the last stored references are considered. The barrier usually comes right behind the store.
	/// </summary>
	private const int MaximumCandidates = 8;

	private readonly WriteBarrierCode original;
	private readonly WriteBarrierMarks marks;

	protected override string Name => "write barrier";

	protected override bool IsComplete => Memory.StoredReferences.TakeLast(MaximumCandidates).Any(r => original.GetMarks(Services, Terms, r).IsSameAs(marks));

	/// <summary>
	/// Creates a copy.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method, which knows the stored references.</param>
	/// <param name="original">The code that should have been copied.</param>
	public WriteBarrierCopy(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, WriteBarrierCode original)
		: base(services, terms, graph, memory)
	{
		this.original = original;
		marks = new WriteBarrierMarks(terms);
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
