using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that runs the static constructor of a class if it has not run yet.
/// </summary>
internal sealed class ClassInitialization : RuntimeRegion
{
	private readonly EffectRecorder recorder;
	private readonly ManagedType type;
	private readonly long origin;
	private bool isInitialized;

	protected override string Name => "class initialization";

	protected override bool IsComplete => isInitialized;

	/// <summary>
	/// The call of the runtime is an effect of the method like any other call, so nothing is lost by leaving before it.
	/// </summary>
	protected override bool CanLeave => true;

	/// <summary>
	/// Creates an initialization.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="recorder">The effects of the method, to which the initialization is added.</param>
	/// <param name="type">The class.</param>
	/// <param name="origin">The address of the branch.</param>
	public ClassInitialization(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, EffectRecorder recorder, ManagedType type, long origin)
		: base(services, terms, graph, memory)
	{
		this.recorder = recorder;
		this.type = type;
		this.origin = origin;
	}

	public override void Skip()
	{
		recorder.InitializeClass(origin, type);
	}

	protected override bool TryCall(ulong address, HelperRole role, Term argument)
	{
		if (role is not HelperRole.InitializeClass || argument.Kind is not TermKind.TypeHandle || argument.Tag != type)
		{
			return false;
		}
		recorder.InitializeClass((long)address, type);
		isInitialized = true;
		return true;
	}
}
