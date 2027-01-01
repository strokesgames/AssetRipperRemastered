namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The run needs something that has to be there from the start. After <see cref="Prepare"/> it can begin again.
/// </summary>
/// <param name="what">What was missing.</param>
/// <param name="prepare">Makes it, while nothing else runs.</param>
internal sealed class RestartException(string what, Action prepare) : Exception(what)
{
	/// <summary>
	/// Makes what was missing.
	/// </summary>
	public Action Prepare => prepare;
}
