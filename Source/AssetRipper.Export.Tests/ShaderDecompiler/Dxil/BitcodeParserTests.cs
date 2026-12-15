using AssetRipper.ShaderDecompiler.Dxil;
using AssetRipper.ShaderDecompiler.Dxil.Bitcode;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Dxil;

/// <summary>
/// Tests for the LLVM bitstream reader and the block parser on hand-written streams.
/// </summary>
internal class BitcodeParserTests
{
	[Test]
	public async Task FixedFieldsAreReadLeastSignificantBitFirstAcrossBytes()
	{
		BitcodeWriter writer = new();
		writer.Emit(0b101, 3);
		writer.Emit(0x1234, 13);
		writer.Emit(0xABCDEF, 24);
		BitstreamReader reader = new(writer.ToArray());

		using (Assert.Multiple())
		{
			await Assert.That(reader.Read(3)).IsEqualTo(0b101UL);
			await Assert.That(reader.Read(13)).IsEqualTo(0x1234UL);
			await Assert.That(reader.Read(24)).IsEqualTo(0xABCDEFUL);
		}
	}

	[Test]
	[Arguments(0UL, 6)]
	[Arguments(31UL, 6)]
	[Arguments(32UL, 6)]
	[Arguments(123456789UL, 6)]
	[Arguments(0xFFFFFFFFUL, 8)]
	public async Task VariableBitRateFieldsRoundTrip(ulong value, int width)
	{
		BitcodeWriter writer = new();
		writer.EmitVbr(value, width);
		BitstreamReader reader = new(writer.ToArray());

		await Assert.That(reader.ReadVbr(width)).IsEqualTo(value);
	}

	[Test]
	public async Task ReadingPastTheEndThrows()
	{
		BitstreamReader reader = new([0xFF]);

		await Assert.That(() => reader.Read(9)).Throws<DxilException>();
	}

	[Test]
	public async Task DataWithoutTheMagicIsRejected()
	{
		await Assert.That(() => BitcodeParser.Parse([0x42, 0x43, 0x00, 0x00, 0, 0, 0, 0])).Throws<DxilException>().WithMessageContaining("magic", StringComparison.Ordinal);
	}

	[Test]
	public async Task UnabbreviatedRecordsAndNestedBlocksKeepTheirOrder()
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(8, 3);
		writer.Record(1, 7);
		writer.EnterBlock(9, 4);
		writer.Record(2, 1, 2, 3);
		writer.ExitBlock();
		writer.Record(3);
		writer.ExitBlock();

		List<BitcodeBlock> blocks = BitcodeParser.Parse(writer.ToArray());
		BitcodeBlock module = blocks.Single();

		using (Assert.Multiple())
		{
			await Assert.That(module.Id).IsEqualTo(8u);
			await Assert.That(module.Items.Count).IsEqualTo(3);
			await Assert.That(((BitcodeRecord)module.Items[0]).Operands).IsEquivalentTo(new ulong[] { 7 });
			await Assert.That(((BitcodeBlock)module.Items[1]).Records.Single().Operands).IsEquivalentTo(new ulong[] { 1, 2, 3 });
			await Assert.That(((BitcodeRecord)module.Items[2]).Code).IsEqualTo(3u);
		}
	}

	[Test]
	public async Task AbbreviatedRecordsDecodeLiteralFixedVbrArrayAndChar6Fields()
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(14, 4);
		// [literal code 5, fixed(4), vbr(3), array of char6]
		writer.DefineAbbreviation((0, 5), (1, 4), (2, 3), (3, 0), (4, 0));
		writer.Emit(4, 4);
		writer.Emit(9, 4);
		writer.EmitVbr(20, 3);
		writer.EmitVbr(3, 6);
		writer.Emit(0, 6);
		writer.Emit(26, 6);
		writer.Emit(63, 6);
		writer.ExitBlock();

		BitcodeRecord record = BitcodeParser.Parse(writer.ToArray()).Single().Records.Single();

		using (Assert.Multiple())
		{
			await Assert.That(record.Code).IsEqualTo(5u);
			await Assert.That(record.Operands[0]).IsEqualTo(9UL);
			await Assert.That(record.Operands[1]).IsEqualTo(20UL);
			await Assert.That(record.GetString(2)).IsEqualTo("aA_");
		}
	}

	[Test]
	public async Task BlobFieldsAreReadAsAlignedBytes()
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(15, 4);
		writer.DefineAbbreviation((0, 35), (5, 0));
		writer.Emit(4, 4);
		writer.EmitVbr(3, 6);
		writer.Align32();
		writer.Emit(0x11, 8);
		writer.Emit(0x22, 8);
		writer.Emit(0x33, 8);
		writer.Align32();
		writer.ExitBlock();

		BitcodeRecord record = BitcodeParser.Parse(writer.ToArray()).Single().Records.Single();

		await Assert.That(record.Blob).IsEquivalentTo(new byte[] { 0x11, 0x22, 0x33 });
	}

	[Test]
	public async Task BlockInfoAbbreviationsApplyToTheirTargetBlock()
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(8, 3);
		writer.EnterBlock(BitcodeParser.BlockInfoBlockId, 2);
		writer.Record(1, 11);
		writer.DefineAbbreviation((0, 4), (1, 8));
		writer.ExitBlock();
		writer.EnterBlock(11, 4);
		writer.Emit(4, 4);
		writer.Emit(200, 8);
		writer.ExitBlock();
		writer.ExitBlock();

		BitcodeBlock constants = BitcodeParser.Parse(writer.ToArray()).Single().Blocks.Single(b => b.Id == 11);
		BitcodeRecord record = constants.Records.Single();

		using (Assert.Multiple())
		{
			await Assert.That(record.Code).IsEqualTo(4u);
			await Assert.That(record.Operands).IsEquivalentTo(new ulong[] { 200 });
		}
	}

	[Test]
	public async Task AnUndefinedAbbreviationIsAnError()
	{
		BitcodeWriter writer = new();
		writer.Magic();
		writer.EnterBlock(8, 3);
		writer.Emit(5, 3);
		writer.ExitBlock();

		await Assert.That(() => BitcodeParser.Parse(writer.ToArray())).Throws<DxilException>().WithMessageContaining("undefined abbreviation", StringComparison.Ordinal);
	}
}
