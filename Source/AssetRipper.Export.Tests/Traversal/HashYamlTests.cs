using AssetRipper.Export.UnityProjects;
using AssetRipper.SourceGenerated.Subclasses.Hash128;
using AssetRipper.Yaml;

namespace AssetRipper.Export.Tests.Traversal;

internal class HashYamlTests
{
	/// <summary>
	/// The hash of a terrain in the lighting data that Unity 6000.0.79f1 baked, as its bytes and as the text the editor writes for them.
	/// </summary>
	[Test]
	public async Task HashIsWrittenInTheOrderOfItsBytes()
	{
		Hash128_5 hash = new();
		hash.Bytes__0 = 0x40;
		hash.Bytes__1 = 0xb5;
		hash.Bytes__2 = 0x16;
		hash.Bytes__3 = 0x73;
		hash.Bytes__4 = 0x12;
		hash.Bytes__5 = 0x77;
		hash.Bytes__6 = 0xf8;
		hash.Bytes__7 = 0x47;
		hash.Bytes__8 = 0x4a;
		hash.Bytes__9 = 0x0b;
		hash.Bytes_10 = 0x75;
		hash.Bytes_11 = 0xd3;
		hash.Bytes_12 = 0x95;
		hash.Bytes_13 = 0xd1;
		hash.Bytes_14 = 0xfb;
		hash.Bytes_15 = 0x94;

		YamlMappingNode node = (YamlMappingNode)new YamlWalker().ExportYamlNode(hash);

		await Assert.That(node.Children.Single(pair => pair.Key.ToString() == "Hash").Value.ToString()).IsEqualTo("40b516731277f8474a0b75d395d1fb94");
	}
}
