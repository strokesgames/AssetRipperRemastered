using AssetRipper.ShaderDecompiler.ShaderLab;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the numbers written in ShaderLab property declarations.
/// </summary>
internal class ShaderLabNumbersTests
{
	[Test]
	[Arguments(6, "6")]
	[Arguments(33, "33")]
	[Arguments(-1, "-1")]
	[Arguments(-1000, "-1000")]
	[Arguments(0, "0")]
	[Arguments(100_000_000, "100000000")]
	public async Task IntegerBitsAreWrittenAsTheInteger(int bits, string expected)
	{
		await Assert.That(ShaderLabNumbers.FormatIntegerDefault(BitConverter.Int32BitsToSingle(bits))).IsEqualTo(expected);
	}

	[Test]
	[Arguments(6, 6)]
	[Arguments(-1, -1)]
	[Arguments(0, 0)]
	[Arguments(1077936128, 3)]
	public async Task IntegerDefaultsAreReadAsTheIntegerTheyHold(int bits, int expected)
	{
		await Assert.That(ShaderLabNumbers.ReadIntegerDefault(BitConverter.Int32BitsToSingle(bits))).IsEqualTo(expected);
	}

	[Test]
	[Arguments(3f, "3")]
	[Arguments(-2f, "-2")]
	[Arguments(2.6f, "3")]
	public async Task OrdinaryFloatsAreWrittenRounded(float value, string expected)
	{
		await Assert.That(ShaderLabNumbers.FormatIntegerDefault(value)).IsEqualTo(expected);
	}

	[Test]
	[Arguments(1e-5f, "0.00001")]
	[Arguments(0.5f, "0.5")]
	[Arguments(1e20f, "100000002004087734272")]
	public async Task FloatsAreWrittenWithoutExponents(float value, string expected)
	{
		await Assert.That(ShaderLabNumbers.Format(value)).IsEqualTo(expected);
	}
}
