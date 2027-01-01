namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A run has used all its instructions, its stack or its memory. That happens with random values and says nothing about the code.
/// </summary>
/// <param name="what">What the run has used up.</param>
internal sealed class BudgetException(string what) : Exception($"no {what} left")
{
	/// <summary>
	/// Whether it was the space that all runs share. Then it is not the fault of the code.
	/// </summary>
	public bool IsShared => what.StartsWith("memory for", StringComparison.Ordinal);
}
