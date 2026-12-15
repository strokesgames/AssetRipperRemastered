using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.IO.Writing;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_141;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Release fields that Unity 7 appends to engine classes.
/// </summary>
internal class Unity7AppendedFieldsTests
{
	private const string ScenePath = "Assets/Scenes/Main.unity";
	private static readonly UnityVersion Unity7 = new(7000, 0, 0, UnityVersionType.Alpha, 23);
	private static readonly UnityVersion Unity6 = new(6000, 0, 79, UnityVersionType.Final, 1);

	/// <summary>
	/// m_GraphicsAPIUGKFlags with two entries, as in the corpus player.
	/// </summary>
	private static readonly byte[] GraphicsApiFlags = [2, 0, 0, 0, 1, 0, 0, 0, 4, 0, 0, 0];

	[Test]
	public async Task Unity7BuildSettingsWithItsAppendedFieldIsRead()
	{
		IUnityObjectBase? asset = ReadBuildSettings(Unity7, GraphicsApiFlags);
		using (Assert.Multiple())
		{
			await Assert.That(asset).IsAssignableTo<IBuildSettings>();
			await Assert.That((asset as IBuildSettings)?.Scenes.Select(s => s.String).ToArray()).IsEquivalentTo([ScenePath])
				.Because("the scene list gives exported scenes their original paths");
		}
	}

	[Test]
	public async Task Unity6BuildSettingsWithExtraBytesStaysUnreadable()
	{
		IUnityObjectBase? asset = ReadBuildSettings(Unity6, GraphicsApiFlags);
		await Assert.That(asset).IsTypeOf<UnreadableObject>();
	}

	[Test]
	public async Task Unity7BuildSettingsWithBytesThatAreNotTheAppendedFieldStaysUnreadable()
	{
		IUnityObjectBase? asset = ReadBuildSettings(Unity7, [5, 0, 0, 0, 1, 0, 0, 0]);
		await Assert.That(asset).IsTypeOf<UnreadableObject>();
	}

	private static IUnityObjectBase? ReadBuildSettings(UnityVersion version, byte[] appended)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(version);
		IBuildSettings settings = collection.CreateBuildSettings();
		settings.Scenes.Add(ScenePath);

		using MemoryStream stream = new();
		using (AssetWriter writer = new(stream, collection))
		{
			// The collection's transfer flags choose the layout, for writing here as for reading in the factory.
			settings.Write(writer);
		}
		byte[] data = [.. stream.ToArray(), .. appended];

		using BaseManager manager = new(_ => { });
		GameAssetFactory factory = new(manager);
		SerializedFile file = new SerializedFileBuilder().Build();
		return factory.ReadAsset(new AssetInfo(collection, 1000, (int)ClassIDType.BuildSettings), data, null, file);
	}
}
