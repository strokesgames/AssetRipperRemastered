using AssetRipper.Import.AssetCreation;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.IO.Files.SerializedFiles.Parser;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// The warning for Unity 7 files that contain data components.
/// </summary>
internal class DataComponentDiagnosticsTests
{
	[Test]
	public async Task DataComponentsAreReportedOncePerFile()
	{
		SerializedFile file = CreateFile(new DataComponentOwner(5, 1));
		bool first = DataComponentDiagnostics.ReportIfPresent(file);
		bool second = DataComponentDiagnostics.ReportIfPresent(file);
		using (Assert.Multiple())
		{
			await Assert.That(first).IsTrue();
			await Assert.That(second).IsFalse();
		}
	}

	[Test]
	public async Task FilesWithoutDataComponentsAreNotReported()
	{
		await Assert.That(DataComponentDiagnostics.ReportIfPresent(CreateFile())).IsFalse();
	}

	private static SerializedFile CreateFile(params ReadOnlySpan<DataComponentOwner> owners)
	{
		SerializedFileBuilder builder = new();
		builder.Generation = FormatVersion.DataComponentHideFlagsInPayload;
		builder.Version = new UnityVersion(7000, 0, 0, UnityVersionType.Alpha, 23);
		builder.DataComponentOwners.AddRange(owners);
		return builder.Build();
	}
}
