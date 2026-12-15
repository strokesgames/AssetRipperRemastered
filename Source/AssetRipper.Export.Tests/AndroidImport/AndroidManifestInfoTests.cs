using AssetRipper.Import.Platforms.Android;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.AndroidImport;

internal class AndroidManifestInfoTests
{
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task PackageAndVersionAreReadFromBothStringPoolEncodings(bool utf8)
	{
		byte[] data = ManifestBuilder.Build("com.example.game", 42, "1.2.3", utf8);

		bool read = AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out string? error);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsTrue().Because(error ?? string.Empty);
			await Assert.That(info!.PackageName).IsEqualTo("com.example.game");
			await Assert.That(info.VersionCode).IsEqualTo(42);
			await Assert.That(info.VersionName).IsEqualTo("1.2.3");
		}
	}

	[Test]
	[Arguments(ManifestBuilder.VersionCodeEncoding.DecimalInteger)]
	[Arguments(ManifestBuilder.VersionCodeEncoding.HexadecimalInteger)]
	[Arguments(ManifestBuilder.VersionCodeEncoding.String)]
	public async Task VersionCodeIsReadFromIntegersAndStrings(ManifestBuilder.VersionCodeEncoding encoding)
	{
		byte[] data = ManifestBuilder.Build(versionCode: 2100000000, encoding: encoding);

		AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		await Assert.That(info!.VersionCode).IsEqualTo(2100000000);
	}

	[Test]
	public async Task MissingVersionCodeIsNull()
	{
		byte[] data = ManifestBuilder.Build(encoding: ManifestBuilder.VersionCodeEncoding.Omitted);

		AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		using (Assert.Multiple())
		{
			await Assert.That(info!.VersionCode).IsNull();
			await Assert.That(info.PackageName).IsEqualTo("com.example.game");
		}
	}

	[Test]
	public async Task AttributesAreMatchedByResourceIdWhenTheirNamesWereBlanked()
	{
		byte[] data = ManifestBuilder.Build(blankAttributeNames: true);

		AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		using (Assert.Multiple())
		{
			await Assert.That(info!.VersionCode).IsEqualTo(42);
			await Assert.That(info.VersionName).IsEqualTo("1.2.3");
		}
	}

	[Test]
	public async Task AttributesAreMatchedByNameWithoutAResourceMap()
	{
		byte[] data = ManifestBuilder.Build(writeResourceMap: false);

		AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		using (Assert.Multiple())
		{
			await Assert.That(info!.VersionCode).IsEqualTo(42);
			await Assert.That(info.VersionName).IsEqualTo("1.2.3");
		}
	}

	[Test]
	public async Task MissingPackageIsNullButTheManifestIsStillRead()
	{
		byte[] data = ManifestBuilder.Build(packageName: null);

		bool read = AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsTrue();
			await Assert.That(info!.PackageName).IsNull();
			await Assert.That(info.VersionCode).IsEqualTo(42);
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task LongStringsUseTheTwoUnitLengthForm(bool utf8)
	{
		// UTF-16 lengths of 0x8000 or more and UTF-8 lengths of 0x80 or more take a second length unit.
		string versionName = new('v', utf8 ? 300 : 0x8001);
		byte[] data = ManifestBuilder.Build(versionName: versionName, utf8: utf8);

		AndroidManifestInfo.TryRead(data, out AndroidManifestInfo? info, out _);
		await Assert.That(info!.VersionName).IsEqualTo(versionName);
	}

	[Test]
	public async Task NonAsciiStringsAreDecoded()
	{
		byte[] utf8 = ManifestBuilder.Build(versionName: "Version é中", utf8: true);
		byte[] utf16 = ManifestBuilder.Build(versionName: "Version é中", utf8: false);

		AndroidManifestInfo.TryRead(utf8, out AndroidManifestInfo? fromUtf8, out _);
		AndroidManifestInfo.TryRead(utf16, out AndroidManifestInfo? fromUtf16, out _);
		using (Assert.Multiple())
		{
			await Assert.That(fromUtf8!.VersionName).IsEqualTo("Version é中");
			await Assert.That(fromUtf16!.VersionName).IsEqualTo("Version é中");
		}
	}

	[Test]
	public async Task OtherRootElementsAreRejected()
	{
		byte[] data = ManifestBuilder.Build(rootName: "resources");

		bool read = AndroidManifestInfo.TryRead(data, out _, out string? error);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsFalse();
			await Assert.That(error).Contains("resources");
		}
	}

	[Test]
	public async Task TextXmlIsRejected()
	{
		byte[] data = "<?xml version=\"1.0\"?><manifest package=\"com.example.game\"/>"u8.ToArray();

		bool read = AndroidManifestInfo.TryRead(data, out _, out string? error);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsFalse();
			await Assert.That(error).IsNotNull();
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task EveryTruncationFailsWithoutThrowing(bool utf8)
	{
		byte[] full = ManifestBuilder.Build(utf8: utf8);
		int startElementEnd = FindStartElementEnd(full);
		for (int length = 0; length < full.Length; length++)
		{
			byte[] truncated = full[..length];
			if (length >= 8)
			{
				// Keep the declared size consistent, so the reader walks into the cut chunk instead of stopping at the header.
				BinaryPrimitives.WriteUInt32LittleEndian(truncated.AsSpan(4), (uint)length);
			}

			bool read = AndroidManifestInfo.TryRead(truncated, out AndroidManifestInfo? info, out string? error);
			if (length < startElementEnd)
			{
				await Assert.That(read).IsFalse().Because($"length {length}");
				await Assert.That(error).IsNotNull();
			}
			else
			{
				await Assert.That(info!.PackageName).IsEqualTo("com.example.game");
			}
		}
	}

	[Test]
	[Arguments(0x00)]
	[Arguments(0x7F)]
	[Arguments(0xFF)]
	public async Task CorruptingAnyByteNeverThrows(int value)
	{
		byte[] full = ManifestBuilder.Build(utf8: value == 0x7F);
		int failures = 0;
		for (int i = 0; i < full.Length; i++)
		{
			byte[] corrupted = (byte[])full.Clone();
			corrupted[i] = (byte)value;
			if (!AndroidManifestInfo.TryRead(corrupted, out _, out _))
			{
				failures++;
			}
		}
		// Reaching this point means no input threw; some corruptions must also have been detected.
		await Assert.That(failures).IsGreaterThan(0);
	}

	[Test]
	public async Task RandomBytesFailWithoutThrowing()
	{
		Random random = new(1234);
		for (int i = 0; i < 2000; i++)
		{
			byte[] data = new byte[random.Next(0, 512)];
			random.NextBytes(data);
			if (data.Length >= 8 && random.Next(2) == 0)
			{
				// Half of the inputs get a valid document header so the chunk parser is exercised too.
				BinaryPrimitives.WriteUInt16LittleEndian(data, 0x0003);
				BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 8);
				BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)data.Length);
			}

			bool read = AndroidManifestInfo.TryRead(data, out _, out string? error);
			await Assert.That(read).IsFalse().Because($"input {i}");
			await Assert.That(error).IsNotNull();
		}
	}

	[Test]
	public async Task ChunkSizesThatOverflowAreRejected()
	{
		byte[] data = ManifestBuilder.Build();
		// The string pool chunk starts right after the 8-byte document header; give it an enormous size.
		BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12), uint.MaxValue);

		bool read = AndroidManifestInfo.TryRead(data, out _, out string? error);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsFalse();
			await Assert.That(error).Contains("malformed");
		}
	}

	[Test]
	public async Task HugeStringCountsAreRejected()
	{
		byte[] data = ManifestBuilder.Build();
		// The string count is the first field after the string pool chunk header.
		BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16), 0x40000000);

		bool read = AndroidManifestInfo.TryRead(data, out _, out string? error);
		using (Assert.Multiple())
		{
			await Assert.That(read).IsFalse();
			await Assert.That(error).Contains("string pool");
		}
	}

	/// <summary>
	/// Finds the end of the first start element chunk, after which a truncated document is complete enough to read.
	/// </summary>
	private static int FindStartElementEnd(byte[] data)
	{
		int offset = 8;
		while (offset + 8 <= data.Length)
		{
			ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));
			int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + 4));
			if (type == 0x0102)
			{
				return offset + size;
			}
			offset += size;
		}
		throw new InvalidOperationException("The document has no start element.");
	}
}
