using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class EncodedMetadataUsagesTests
{
	private static MetadataUsageReference? Find(ulong content, float version, ulong address = 8)
	{
		TableImage image = new(NativePlatform.Windows, new BinaryBuilder(32).Long(8, content));
		return new EncodedMetadataUsages(image, version).Find(address);
	}

	[Test]
	[Arguments(0x2000000BUL, 31f, MetadataUsageKind.Class, 5U)]
	[Arguments(0x4000000BUL, 31f, MetadataUsageKind.Type, 5U)]
	[Arguments(0x60000001UL, 27f, MetadataUsageKind.Method, 0U)]
	[Arguments(0x80000003UL, 27f, MetadataUsageKind.Field, 1U)]
	[Arguments(0xBFFFFFFFUL, 31f, MetadataUsageKind.String, 0xFFFFFFFU)]
	[Arguments(0xC0000003UL, 39f, MetadataUsageKind.GenericMethod, 1U)]
	[Arguments(0xE0000003UL, 39f, MetadataUsageKind.FieldData, 1U)]
	[Arguments(0x20000003UL, 107f, MetadataUsageKind.Class, 1U)]
	[Arguments(0x40000003UL, 107f, MetadataUsageKind.Method, 1U)]
	[Arguments(0xC0000003UL, 107f, MetadataUsageKind.FieldData, 1U)]
	public async Task AReferenceHasAKindAndAnIndex(ulong content, float version, MetadataUsageKind kind, uint index)
	{
		await Assert.That(Find(content, version)).IsEqualTo(new MetadataUsageReference(kind, index));
	}

	[Test]
	[Arguments(0x2000000AUL)]
	[Arguments(0x00000001UL)]
	[Arguments(0x120000001UL)]
	[Arguments(0UL)]
	[Arguments(ulong.MaxValue)]
	public async Task OtherContentIsNoReference(ulong content)
	{
		await Assert.That(Find(content, 31)).IsNull();
	}

	[Test]
	public async Task ASlotIsAtAnAlignedAddressInTheFile()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(0x2000000B00000000, 31, 12)).IsNull();
			await Assert.That(Find(0x2000000B, 31, 32)).IsNull();
			await Assert.That(Find(0xE0000003, 107)).IsNull().Because("this version has one kind less");
		}
	}
}
