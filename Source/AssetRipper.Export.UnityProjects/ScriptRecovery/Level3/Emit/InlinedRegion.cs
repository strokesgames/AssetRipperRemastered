using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Several blocks that are the code of another method.
/// </summary>
/// <param name="Method">The caller with the call in place of these blocks.</param>
/// <param name="Callee">The other method.</param>
/// <param name="BlockCount">The number of blocks that the longest way through the code enters.</param>
/// <param name="ArgumentCount">The number of arguments.</param>
/// <param name="IsDirect">Whether the caller uses the return value as it is, or goes on in the next block if it is true.</param>
internal sealed record InlinedRegion(LiftedMethod Method, CalleeMeaning Callee, int BlockCount, int ArgumentCount, bool IsDirect) : IComparable<InlinedRegion>
{
	/// <summary>
	/// Whether a call explains more than another one. A comparison is more common in source code than a conversion, and of two opposite
	/// comparisons the one that needs no negation.
	/// </summary>
	/// <returns>Zero if nothing makes one of them more likely.</returns>
	public int CompareTo(InlinedRegion? other)
	{
		if (other is null)
		{
			return 1;
		}
		int result = BlockCount.CompareTo(other.BlockCount);
		if (result == 0)
		{
			result = other.IsConversion.CompareTo(IsConversion);
		}
		if (result == 0)
		{
			result = IsDirect.CompareTo(other.IsDirect);
		}
		return result == 0 ? other.ArgumentCount.CompareTo(ArgumentCount) : result;
	}

	private bool IsConversion => Callee.Method.Method.Definition is { IsSpecialName: true, Name.Value: "op_Implicit" or "op_Explicit" };
}
