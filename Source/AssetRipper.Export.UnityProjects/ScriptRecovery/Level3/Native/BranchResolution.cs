using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a conditional jump means: either the method goes on at one place, or it has a branch of its own.
/// </summary>
internal sealed class BranchResolution
{
	/// <summary>
	/// The condition of the branch, or null if there is only one way.
	/// </summary>
	public Term? Condition { get; }

	/// <summary>
	/// The only way, or the one that is taken if the condition holds.
	/// </summary>
	public (ulong Address, NativeState State) First { get; }

	/// <summary>
	/// The way that is taken if the condition does not hold.
	/// </summary>
	public (ulong Address, NativeState State) Second { get; }

	private BranchResolution(Term? condition, (ulong, NativeState) first, (ulong, NativeState) second)
	{
		Condition = condition;
		First = first;
		Second = second;
	}

	/// <summary>
	/// The method goes on at one place.
	/// </summary>
	public static BranchResolution Continue(ulong address, NativeState state)
	{
		return new BranchResolution(null, (address, state), (address, state));
	}

	/// <summary>
	/// The method goes on at one of two places.
	/// </summary>
	public static BranchResolution Choose(Term condition, (ulong Address, NativeState State) whenTrue, (ulong Address, NativeState State) whenFalse)
	{
		return new BranchResolution(condition, whenTrue, whenFalse);
	}
}
