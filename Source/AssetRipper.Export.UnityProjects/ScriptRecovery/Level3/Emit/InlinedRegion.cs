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
/// <param name="ExplainsCheck">Whether the null check right before the code is about the object on which the method is called.</param>
/// <param name="IsResultLost">Whether the method returns something that the caller does not use.</param>
internal sealed record InlinedRegion(LiftedMethod Method, CalleeMeaning Callee, int BlockCount, int ArgumentCount, bool IsDirect, bool ExplainsCheck, bool IsResultLost) : IComparable<InlinedRegion>
{
	/// <summary>
	/// Whether a call explains more than another one. Several methods can begin in the same way, and the one whose value is used explains
	/// what comes behind it, too. A comparison is more common in source code than a conversion, and of two opposite
	/// comparisons the one that needs no negation. An operator is more common than a method that does the same, but <c>a == b</c> does not
	/// check whether a is null and <c>a.Equals(b)</c> does.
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
			result = other.IsResultLost.CompareTo(IsResultLost);
		}
		if (result == 0)
		{
			result = ExplainsCheck.CompareTo(other.ExplainsCheck);
		}
		if (result == 0)
		{
			result = other.IsConversion.CompareTo(IsConversion);
		}
		if (result == 0)
		{
			result = IsDirect.CompareTo(other.IsDirect);
		}
		if (result == 0)
		{
			result = other.ArgumentCount.CompareTo(ArgumentCount);
		}
		return result == 0 ? IsComparison.CompareTo(other.IsComparison) : result;
	}

	private bool IsComparison => Callee.Method.Method.Definition is { IsSpecialName: true, Name.Value: "op_Equality" or "op_Inequality" };

	private bool IsConversion => Callee.Method.Method.Definition is { IsSpecialName: true, Name.Value: "op_Implicit" or "op_Explicit" };
}
