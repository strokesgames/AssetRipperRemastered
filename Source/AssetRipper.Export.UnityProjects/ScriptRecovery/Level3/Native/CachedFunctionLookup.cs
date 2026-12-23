using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that finds a function outside of the game the first time it runs, and keeps the pointer in a global variable.
/// </summary>
internal abstract class CachedFunctionLookup : RuntimeRegion
{
	private readonly Term cached;
	private bool isKept;

	/// <summary>
	/// The address of the variable.
	/// </summary>
	protected ulong Variable { get; }

	/// <summary>
	/// The pointer that the lookup has found, or null before that.
	/// </summary>
	protected Term? Function { get; set; }

	protected override bool IsComplete => isKept;

	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code of the method.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="variable">The address of the variable.</param>
	/// <param name="cached">What the method has read from the variable.</param>
	protected CachedFunctionLookup(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory, ulong variable, Term cached)
		: base(services, terms, graph, memory)
	{
		Variable = variable;
		this.cached = cached;
	}

	/// <summary>
	/// If the variable is set, it holds what the lookup would find.
	/// </summary>
	public override void Explain(NativeState state)
	{
		if (Function is { } function)
		{
			state.Simplify(v => v == cached ? function : v);
		}
	}

	protected override bool TryStore(Term address, Term value)
	{
		if (isKept || Function is null || value != Function || RuntimeValue.GetImageAddress(address) != Variable)
		{
			return false;
		}
		isKept = true;
		return true;
	}
}
