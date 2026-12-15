using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using System.Text.Json;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ScriptRecovery;

internal class PackageScriptIndexCompressionTests
{
	private static readonly byte[] ZstandardMagic = [0x28, 0xB5, 0x2F, 0xFD];

	[Test]
	public async Task EmbeddedIndexIsStoredAsZstandard()
	{
		string[] names = typeof(PackageScriptIndexCompression).Assembly.GetManifestResourceNames();
		byte[] header = new byte[4];
		using (Stream? stream = typeof(PackageScriptIndexCompression).Assembly.GetManifestResourceStream(PackageScriptIndexCompression.EmbeddedResourceName))
		{
			await Assert.That(stream).IsNotNull();
			stream!.ReadExactly(header);
		}

		using (Assert.Multiple())
		{
			await Assert.That(names).Contains(PackageScriptIndexCompression.EmbeddedResourceName);
			await Assert.That(names.Any(n => n.EndsWith(".json.gz", StringComparison.Ordinal))).IsFalse().Because("the gzip copy of the index must not be embedded as well");
			await Assert.That(header).IsEquivalentTo(ZstandardMagic, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task EmbeddedIndexLoads()
	{
		PackageScriptIndexFile? file = PackageScriptIndexCompression.ReadEmbedded();

		await Assert.That(file).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(file!.FormatVersion).IsEqualTo(PackageScriptIndexFile.CurrentFormatVersion);
			await Assert.That(file.Packages.Any(p => p.Name == "com.unity.ugui" && p.Scripts.Count > 0)).IsTrue();
			await Assert.That(file.EditorManifests).IsNotNull();
			await Assert.That(PackageScriptIndex.FindPackageDefining("UnityEngine.UI")).IsEqualTo("com.unity.ugui");
		}
	}

	[Test]
	public async Task CompressedIndexRoundTrips()
	{
		PackageScriptSet set = new();
		set.Name = "com.example.widgets";
		set.Version = "1.2.3";
		set.Unity = "2021.3";
		set.Assemblies = ["Example.Widgets"];
		set.Scripts = [["Example.Widgets", "Example.Widgets", "Spinner", "0123456789abcdef0123456789abcdef"]];
		set.Editors = ["2021.3.58f1"];
		PackageScriptIndexFile file = new();
		file.Packages = [set];

		using MemoryStream stream = new();
		using (Stream compressed = PackageScriptIndexCompression.CreateCompressionStream(stream))
		{
			JsonSerializer.Serialize(compressed, file, PackageScriptIndexFileContext.Default.PackageScriptIndexFile);
		}
		byte[] header = stream.ToArray()[..4];
		stream.Position = 0;
		PackageScriptIndexFile? read = PackageScriptIndexCompression.Read(stream);

		await Assert.That(read).IsNotNull();
		PackageScriptSet readSet = read!.Packages.Single();
		using (Assert.Multiple())
		{
			await Assert.That(header).IsEquivalentTo(ZstandardMagic, CollectionOrdering.Matching);
			await Assert.That(read.FormatVersion).IsEqualTo(PackageScriptIndexFile.CurrentFormatVersion);
			await Assert.That(readSet.Name).IsEqualTo("com.example.widgets");
			await Assert.That(readSet.Version).IsEqualTo("1.2.3");
			await Assert.That(readSet.Unity).IsEqualTo("2021.3");
			await Assert.That(readSet.Assemblies).IsEquivalentTo(new[] { "Example.Widgets" });
			await Assert.That(readSet.Scripts.Single()).IsEquivalentTo(set.Scripts.Single(), CollectionOrdering.Matching);
			await Assert.That(readSet.Editors).IsEquivalentTo(new[] { "2021.3.58f1" });
		}
	}

	[Test]
	public async Task CompressionLeavesTheDestinationOpen()
	{
		using MemoryStream stream = new();
		using (Stream compressed = PackageScriptIndexCompression.CreateCompressionStream(stream))
		{
			compressed.Write("{}"u8);
		}

		await Assert.That(stream.CanWrite).IsTrue().Because("the generator writes the index into a file stream it disposes itself");
	}
}
