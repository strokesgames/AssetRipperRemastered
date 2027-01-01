namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks the results of the C library for numbers that are not finite.
/// </summary>
internal class NumberFunctionsTests
{
	/// <summary>
	/// The runtime says NaN for the first three, but the machine code calls a function that says 1.
	/// </summary>
	[Test]
	[Arguments(-1f, float.PositiveInfinity, 1f)]
	[Arguments(-1f, float.NegativeInfinity, 1f)]
	[Arguments(1f, float.NaN, 1f)]
	[Arguments(0f, float.PositiveInfinity, 0f)]
	[Arguments(-2f, float.PositiveInfinity, float.PositiveInfinity)]
	public async Task PowerFollowsTheStandard(float number, float exponent, float expected)
	{
		await Assert.That(NumberFunctions.TryPower(number, exponent)).IsEqualTo(expected);
	}

	/// <summary>
	/// For finite numbers the machine code of the method runs.
	/// </summary>
	[Test]
	public async Task FiniteNumbersAreLeftToTheMachineCode()
	{
		await Assert.That(NumberFunctions.TryPower(-8f, 0.5f)).IsNull();
	}
}
