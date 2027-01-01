using AssetRipper.IO.Files.BundleFiles.FileStream;
using AssetRipper.IO.Files.Streams.Smart;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// Without realtime global illumination, lighting data contains an empty asset bundle.
/// </summary>
internal class EnlightenDataTests
{
	/// <summary>
	/// The expected bytes are those of original files. Only the gap between the header and the last 10 bytes is different: Unity leaves
	/// random memory in it.
	/// </summary>
	[Test]
	[Arguments("2020.3.22f1", "556E69747946530000000007352E782E7800323032302E332E3232663100000000000000004A0000000A00000018000000C300000000000000000000000000001E000100500000000000")]
	[Arguments("2022.3.62f3", "556E69747946530000000008352E782E7800323032322E332E3632663300000000000000004A0000000A00000018000000C300000000000000000000000000001E000100500000000000")]
	[Arguments("6000.0.79f1", "556E69747946530000000008352E782E7800363030302E302E3739663100000000000000004A0000000A00000018000000C300000000000000000000000000001E000100500000000000")]
	[Arguments("6000.5.3f1", "556E69747946530000000008352E782E7800363030302E352E33663100000000000000004A0000000A00000018000000C30000000000000000000000000000001E000100500000000000")]
	public async Task EmptyBundleHasTheBytesThatUnityWrites(string version, string expected)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));

		await Assert.That(Convert.ToHexString(game.CreateLightingData().EnlightenData)).IsEqualTo(expected);
	}

	[Test]
	[Arguments("2019.4.40f1")]
	[Arguments("2020.3.22f1")]
	[Arguments("6000.0.79f1")]
	public async Task EmptyBundleCanBeRead(string version)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		using SmartStream stream = SmartStream.CreateMemory(game.CreateLightingData().EnlightenData);
		using FileStreamBundleFile bundle = new();

		bundle.Read(stream);

		using (Assert.Multiple())
		{
			await Assert.That(bundle.Header.UnityWebMinimumRevision.String).IsEqualTo(version);
			await Assert.That(bundle.ResourceFiles.Count).IsEqualTo(0);
			await Assert.That(bundle.FailedFiles.Count).IsEqualTo(0);
		}
	}
}
