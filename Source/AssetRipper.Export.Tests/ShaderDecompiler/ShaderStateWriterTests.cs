using AssetRipper.ShaderDecompiler.ShaderLab;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for the render state commands written in ShaderLab passes.
/// </summary>
internal class ShaderStateWriterTests
{
	[Test]
	[Arguments(8, "R")]
	[Arguments(12, "RG")]
	[Arguments(14, "RGB")]
	[Arguments(2, "B")]
	[Arguments(1, "A")]
	[Arguments(9, "RA")]
	[Arguments(0, "0")]
	public async Task ColorMaskUsesUnityChannelBits(int mask, string expected)
	{
		await Assert.That(ShaderStateWriter.FormatColorMask(mask)).IsEqualTo(expected);
	}
}
