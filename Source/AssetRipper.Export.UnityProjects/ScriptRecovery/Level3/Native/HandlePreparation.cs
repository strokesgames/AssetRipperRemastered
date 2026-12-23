using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that has the runtime complete a class or a method before it looks into it: the tables of a class, or the runtime generic context
/// of a method.
/// </summary>
/// <remarks>
/// <para>
/// The runtime does this the first time that anything needs it. It runs no managed code, so the method has nothing to show for it. In
/// contrast to that, <see cref="ClassInitialization"/> runs a static constructor.
/// </para>
/// <para>
/// A method that needs its own context loads its metadata slots in the same place: as long as it has no context, it has never run. Before
/// it has the runtime make the context, it looks once more whether another thread was faster.
/// </para>
/// </remarks>
internal sealed class HandlePreparation : RuntimeRegion
{
	private readonly HelperRole role;
	private readonly Term handle;
	private Term? result;
	private bool isPrepared;

	protected override string Name => "preparation of a handle";

	protected override bool IsComplete => isPrepared;

	/// <summary>
	/// The function that prepares a class returns it, and the one that loads a slot returns what is in it. Nobody uses what the others return.
	/// </summary>
	protected override Term? CallResult => result;

	/// <summary>
	/// Creates a preparation.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="role">What the code has to call.</param>
	/// <param name="handle">The class or method that has been tested.</param>
	public HandlePreparation(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, HelperRole role, Term handle)
		: base(services, terms, graph, memory)
	{
		this.role = role;
		this.handle = handle;
	}

	protected override bool TryCall(ulong address, HelperRole role, Term argument)
	{
		if (role is HelperRole.InitializeMetadata && this.role is HelperRole.PrepareMethod && !isPrepared)
		{
			result = Memory.MarkLoaded(argument);
			return true;
		}
		if (isPrepared || (role != this.role && !(role is HelperRole.SetUpClass && this.role is HelperRole.PrepareClass)) || argument != handle)
		{
			return false;
		}
		isPrepared = true;
		result = role is HelperRole.PrepareClass ? handle : null;
		return true;
	}

	protected override ulong? FindNext(NativeState state, NativeInstruction branch)
	{
		if (isPrepared || branch.GetCondition(Terms, state) is not { } condition || role is not HelperRole.PrepareMethod
			|| !ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue)
			|| tested is not { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.GenericContext, Subject: { } subject } } || subject != handle.Tag)
		{
			return null;
		}
		// Nobody has made the context yet, or the code would not run.
		return isZeroIfTrue ? branch.NearBranchTarget : branch.NextIP;
	}

	protected override bool TryExecute(NativeState state, NativeInstruction instruction)
	{
		return instruction.IsMemoryBarrier(state);
	}
}
