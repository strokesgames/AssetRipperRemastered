using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Short names for the leaves of test terms.
/// </summary>
internal static class TermTestExtensions
{
	/// <summary>
	/// A value nothing is known about.
	/// </summary>
	public static Term Unknown(this TermFactory factory, int width, int index = 0)
	{
		return factory.Symbol(width, index, width, null);
	}

	/// <summary>
	/// A 32-bit number.
	/// </summary>
	public static Term Int32(this TermFactory factory, long value)
	{
		return factory.SignedConstant(value, 32);
	}
}
