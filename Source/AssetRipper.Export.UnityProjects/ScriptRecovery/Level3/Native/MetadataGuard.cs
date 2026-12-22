using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that loads the metadata slots of a method the first time it runs, and then sets a global variable.
/// </summary>
/// <remarks>
/// The barriers between the two make sure that other threads see the slots before the variable. They have no meaning for the method.
/// </remarks>
internal sealed class MetadataGuard : RuntimeRegion
{
	private readonly ulong flag;
	private bool isFlagSet;
	private bool isLoaded;

	protected override string Name => "metadata guard";

	protected override bool IsComplete => isFlagSet && isLoaded;

	/// <summary>
	/// Creates a guard.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method, which learns which slots are loaded.</param>
	/// <param name="flag">The address of the variable.</param>
	public MetadataGuard(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, ulong flag)
		: base(services, terms, graph, memory)
	{
		this.flag = flag;
	}

	protected override bool TryStore(Term address, Term value)
	{
		if (RuntimeValue.GetImageAddress(address) != flag || value is not { IsConstant: true, IsZero: false })
		{
			return false;
		}
		isFlagSet = true;
		return true;
	}

	protected override bool TryCall(ulong address, HelperRole role, Term argument)
	{
		switch (role)
		{
			case HelperRole.InitializeMetadata:
				Memory.MarkLoaded(argument);
				break;
			case HelperRole.InitializeMethodMetadata:
				Memory.MarkEverythingLoaded();
				break;
			default:
				return false;
		}
		isLoaded = true;
		return true;
	}

	protected override bool TryExecute(NativeState state, in Instruction instruction)
	{
		return MemoryBarriers.Contains(state, instruction);
	}
}
