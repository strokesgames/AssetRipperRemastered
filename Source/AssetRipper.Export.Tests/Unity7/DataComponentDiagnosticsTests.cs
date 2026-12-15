using AssetRipper.Import.AssetCreation;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.Primitives;
using System.Buffers.Binary;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// The warning for Unity 7 files whose data component tables could not be interpreted.
/// </summary>
internal class DataComponentDiagnosticsTests
{
	[Test]
	public async Task UninterpretedDataComponentTablesAreReportedOncePerFile()
	{
		SerializedFile uninterpreted = ReadWithOwnerCount(1);
		bool first = DataComponentDiagnostics.ReportIfUnparsed(uninterpreted);
		bool second = DataComponentDiagnostics.ReportIfUnparsed(uninterpreted);
		using (Assert.Multiple())
		{
			await Assert.That(uninterpreted.DataComponents.IsUnparsed).IsTrue();
			await Assert.That(first).IsTrue();
			await Assert.That(second).IsFalse();
		}
	}

	[Test]
	public async Task EmptyDataComponentTablesAreNotReported()
	{
		SerializedFile file = ReadWithOwnerCount(0);
		await Assert.That(DataComponentDiagnostics.ReportIfUnparsed(file)).IsFalse();
	}

	[Test]
	public async Task GenerationTwentySevenIsReportedOnceEvenWhenItsLayoutIsKnown()
	{
		SerializedFileBuilder builder = new();
		builder.Generation = FormatVersion.Unity7EarlyAlpha;
		builder.Version = new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 15);
		using SmartStream written = SmartStream.CreateMemory();
		builder.Build().Write(written);
		using SmartStream stream = SmartStream.CreateMemory(written.ToArray());
		SerializedFile file = SerializedFileScheme.Default.Read(stream, "", "Unity7EarlyFile");

		bool first = DataComponentDiagnostics.ReportIfUnparsed(file);
		bool second = DataComponentDiagnostics.ReportIfUnparsed(file);
		using (Assert.Multiple())
		{
			await Assert.That(file.DataComponents.IsUnparsed).IsFalse();
			await Assert.That(first).IsTrue().Because("generation 27 has never been examined, so reading it is not silent");
			await Assert.That(second).IsFalse();
		}
	}

	/// <summary>
	/// Writes a generation 29 file and sets the first data component count, which the writer leaves at zero.
	/// </summary>
	private static SerializedFile ReadWithOwnerCount(int ownerCount)
	{
		SerializedFileBuilder builder = new();
		builder.Generation = FormatVersion.DataComponentTablesRevision;
		builder.Version = new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 23);
		using SmartStream written = SmartStream.CreateMemory();
		builder.Build().Write(written);
		byte[] bytes = written.ToArray();

		// The metadata ends with the two counts and the empty user information.
		long metadataEnd = 0x30 + BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(0x10));
		BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan((int)metadataEnd - 9), ownerCount);

		using SmartStream stream = SmartStream.CreateMemory(bytes);
		return SerializedFileScheme.Default.Read(stream, "", "Unity7File");
	}
}
