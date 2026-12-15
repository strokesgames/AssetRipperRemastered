using AssetRipper.ShaderDecompiler.ShaderLab;

namespace AssetRipper.Tests.ShaderDecompiler;

/// <summary>
/// Tests for writing the default value of Integer shader properties.
/// </summary>
internal class IntegerPropertyDefaultTests
{
	[Test]
	[Arguments(6, "6")]
	[Arguments(33, "33")]
	[Arguments(-1, "-1")]
	[Arguments(-1000, "-1000")]
	[Arguments(0, "0")]
	public async Task IntegerBitsAreWrittenAsTheInteger(int bits, string expected)
	{
		await Assert.That(IntegerPropertyDefault.Format(BitConverter.Int32BitsToSingle(bits))).IsEqualTo(expected);
	}

	[Test]
	[Arguments(3f, "3")]
	[Arguments(-2f, "-2")]
	[Arguments(2.6f, "3")]
	public async Task OrdinaryFloatsAreWrittenRounded(float value, string expected)
	{
		await Assert.That(IntegerPropertyDefault.Format(value)).IsEqualTo(expected);
	}
}
