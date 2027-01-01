namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Calls that IL2CPP does not compile as calls of the method that the source names.
/// </summary>
/// <remarks>
/// It writes a call of <c>powf</c> for <c>Mathf.Pow</c> and <c>MathF.Pow</c>. The method itself leads to <c>Math.Pow</c>, whose code in the runtime says
/// NaN where the C library says 1, for example for -1 to the power of infinity. So the source is the same, but the machine code of the method is not
/// what runs in its place. For all other arguments the two agree.
/// </remarks>
internal static class NumberFunctions
{
	/// <summary>
	/// The result of the C library for arguments where the machine code of the method has another one, or null for all other calls.
	/// </summary>
	public static NativeValue? TryCall(WitnessMethod called, NativeValue[] arguments)
	{
		if (called is not { FullName: "UnityEngine.Mathf::Pow" or "System.MathF::Pow", Parameters.Length: 2 })
		{
			return null;
		}
		return TryPower((float)arguments[0].Real, (float)arguments[1].Real) is { } result ? NativeValue.Of(result) : null;
	}

	/// <summary>
	/// The power of a number that is not finite, or with an exponent that is not, as the standard for the C library wants it. Null for finite numbers.
	/// </summary>
	public static float? TryPower(float number, float exponent)
	{
		return float.IsFinite(number) && float.IsFinite(exponent) ? null : MathF.Pow(number, exponent);
	}
}
