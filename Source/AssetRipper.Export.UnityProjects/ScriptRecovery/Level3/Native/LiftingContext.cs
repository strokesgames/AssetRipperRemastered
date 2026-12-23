using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Everything about one method that its blocks have in common.
/// </summary>
internal sealed class LiftingContext
{
	/// <summary>
	/// The number of bytes below the stack pointer that belong to a System V function that calls nothing.
	/// </summary>
	private const int SystemVRedZone = 128;

	private readonly Dictionary<StateLocation, Term> undefined = [];
	private readonly Dictionary<Term, bool> portable = [];
	private readonly HashSet<Term> undefinedOnEntry;
	private NativeState? emptyState;

	/// <summary>
	/// What is known about the game.
	/// </summary>
	public LifterServices Services { get; }

	/// <summary>
	/// The write barriers of which the method may contain copies.
	/// </summary>
	public ImmutableArray<WriteBarrierCode> WriteBarriers { get; }

	/// <summary>
	/// The methods that can fail although their callers do not expect it.
	/// </summary>
	public SilentDivisions SilentDivisions { get; }

	/// <summary>
	/// The functions that only find a method and call it.
	/// </summary>
	public Invokers Invokers { get; }

	/// <summary>
	/// The functions that can be a part of a method.
	/// </summary>
	public Outlines Outlines { get; }

	/// <summary>
	/// The functions that only work on the stack of their caller.
	/// </summary>
	public StackFunctions? StackFunctions { get; init; }

	/// <summary>
	/// The functions that repeat the code of a method.
	/// </summary>
	public CodeCopies Copies { get; }

	/// <summary>
	/// The methods that call a function of a native library.
	/// </summary>
	public LibraryCalls LibraryCalls { get; }

	/// <summary>
	/// The factory of the method.
	/// </summary>
	public TermFactory Terms { get; }

	/// <summary>
	/// The method.
	/// </summary>
	public ManagedMethod Method { get; }

	/// <summary>
	/// The code of the method.
	/// </summary>
	public ControlFlowGraph Graph { get; }

	/// <summary>
	/// The order of the code.
	/// </summary>
	public FlowOrder Order { get; }

	/// <summary>
	/// The blocks of the method that only throw an exception.
	/// </summary>
	public ThrowBlocks ThrowBlocks { get; }

	/// <summary>
	/// The registers and the stack when the method starts.
	/// </summary>
	public MethodEntry Entry { get; }

	/// <summary>
	/// The variables whose address the method passes to others.
	/// </summary>
	public FrameVariables Variables { get; }

	/// <summary>
	/// Which way to go where the compiler made two copies of the rest of the method.
	/// </summary>
	public GuardDecisions Decisions { get; }

	/// <summary>
	/// The jumps through tables that were found although <see cref="Graph"/> does not know them, with their targets. The method has to
	/// be lifted again with a graph that does.
	/// </summary>
	public Dictionary<ulong, ImmutableArray<ulong>> NewJumpTables { get; }

	/// <summary>
	/// Places inside a block where another one starts although only one way leads there, see <see cref="LoopChecks"/>.
	/// </summary>
	public IReadOnlySet<ulong> Separations { get; }

	/// <summary>
	/// Whether a method never throws an exception. Compilers leave a call of such a method out of the tables, also if it is in the middle of
	/// a <c>try</c> block, so nothing says where an exception from it would go. It is only asked about calls
	/// without a handler, in methods with handlers.
	/// </summary>
	public Func<ManagedMethod, bool> NeverThrows { get; init; } = _ => false;

	/// <summary>
	/// The addresses of instructions behind which another block has to start, because the source has the border of a block there.
	/// </summary>
	public IReadOnlySet<ulong> Cuts { get; init; } = new HashSet<ulong>();

	/// <summary>
	/// The variables that blocks should find when they start. More are added while the method is followed.
	/// </summary>
	public HashSet<WantedVariable> WantedVariables { get; init; } = [];

	/// <summary>
	/// Adds the start of another block to <see cref="Separations"/>, or returns false if the method has to be followed again for that, or
	/// not at all. Null if nobody can do it.
	/// </summary>
	public Predicate<SeparationException>? TrySeparate { get; init; }

	/// <summary>
	/// What the handlers of the method get.
	/// </summary>
	public HandlerFrames HandlerFrames { get; }

	public LiftingContext(LifterServices services, ImmutableArray<WriteBarrierCode> writeBarriers, SilentDivisions silentDivisions, Invokers invokers, Outlines outlines, CodeCopies copies, LibraryCalls libraryCalls, TermFactory terms, ManagedMethod method, ControlFlowGraph graph, FlowOrder order, GuardDecisions decisions, IReadOnlySet<ulong>? separations = null, Dictionary<ulong, ImmutableArray<ulong>>? newJumpTables = null)
	{
		Services = services;
		WriteBarriers = writeBarriers;
		SilentDivisions = silentDivisions;
		Invokers = invokers;
		Outlines = outlines;
		Copies = copies;
		LibraryCalls = libraryCalls;
		Terms = terms;
		Method = method;
		Graph = graph;
		Order = order;
		ThrowBlocks = new ThrowBlocks(services, graph);
		Decisions = decisions;
		Variables = new FrameVariables(terms);
		Separations = separations ?? new HashSet<ulong>();
		NewJumpTables = newJumpTables ?? [];
		Entry = new MethodEntry(method, services.Convention, services.Types, terms);
		HandlerFrames = new HandlerFrames(services, terms, Entry);
		undefinedOnEntry = Entry.GetUndefinedValues();
	}

	/// <summary>
	/// The number of bytes below the stack pointer that keep their values.
	/// </summary>
	public int RedZone => Services.Image.Platform is NativePlatform.SystemV ? SystemVRedZone : 0;

	/// <summary>
	/// A state of which nothing is known.
	/// </summary>
	public NativeState CreateEmptyState()
	{
		emptyState ??= Entry.CreateEmptyState(GetUndefined);
		NativeState result = emptyState.Clone();
		// Nobody knows whether two blocks begin with the same flags.
		result.Flags = NativeFlags.CreateUndefined(Terms);
		return result;
	}

	/// <summary>
	/// The value of a place about which nothing is known when a block starts.
	/// </summary>
	/// <remarks>
	/// It is the same term in every block and stands for another value in each. That is no problem, because such a term never gets from
	/// one block to the next: see <see cref="IsPortable"/>.
	/// </remarks>
	public Term GetUndefined(StateLocation location)
	{
		if (!undefined.TryGetValue(location, out Term? value))
		{
			value = Terms.Undefined(location.Width);
			undefined.Add(location, value);
		}
		return value;
	}

	/// <summary>
	/// Whether a term means the same in every block, so that it can stand for a value of an earlier block.
	/// </summary>
	/// <remarks>
	/// Undefined values are not portable, except for those that the caller has left in registers. A callee-saved register has to get
	/// its own one back in the end. A variable of the binary can have another value each time it is read.
	/// </remarks>
	public bool IsPortable(Term term)
	{
		if (portable.TryGetValue(term, out bool result))
		{
			return result;
		}
		result = term.Kind switch
		{
			TermKind.Symbol or TermKind.Result or TermKind.Memory => false,
			TermKind.Undefined => undefinedOnEntry.Contains(term),
			TermKind.Runtime => term.Tag is RuntimeValue value && IsPortable(value),
			_ => AreAllPortable(term.Arguments),
		};
		portable.Add(term, result);
		return result;
	}

	private bool AreAllPortable(ImmutableArray<Term> values)
	{
		foreach (Term value in values)
		{
			if (!IsPortable(value))
			{
				return false;
			}
		}
		return true;
	}

	private bool IsPortable(RuntimeValue value)
	{
		return value.Kind is not (RuntimeValueKind.GlobalVariable or RuntimeValueKind.UnloadedSlot or RuntimeValueKind.ConstructorFinished
				or RuntimeValueKind.LoopValue or RuntimeValueKind.ListDistance)
			&& value.Subject switch
			{
				Term subject => IsPortable(subject),
				// The object that a table or a list belongs to is a value of the block, too.
				InterfaceTable table => IsPortable(table.Instance),
				InterfacePosition position => IsPortable(position.Instance) && IsPortable(position.Offset),
				_ => true,
			};
	}
}
