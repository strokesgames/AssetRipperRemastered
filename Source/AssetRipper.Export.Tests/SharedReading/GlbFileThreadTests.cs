using AssetRipper.Export.Modules.Models;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models;
using AssetRipper.Export.Tests.Models.Viewing.Model;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;

namespace AssetRipper.Export.Tests.SharedReading;

/// <summary>
/// An object is saved while an export writes the same mesh or texture, which has other values in that moment.
/// </summary>
internal class GlbFileThreadTests
{
	private static readonly MeshData Shape = ModelTestGame.CreateTriangles(default, new(0, 2, 0), new(1, 0, 0));

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AFileWithSkeletonsWaitsForTheExport(bool isMesh)
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		IMesh mesh = game.CreateMesh("Chair", Shape);
		ITexture2D texture = CreateTexture(game);
		IMeshRenderer renderer = game.AddMesh(chair, mesh);
		IMaterial material = game.Collection.CreateMaterial();
		(_, UnityTexEnv_5 picture) = material.SavedProperties_C21.TexEnvs_AssetDictionary_Utf8String_UnityTexEnv_5!.AddNew();
		picture.Texture.SetAsset(material.Collection, texture);
		renderer.MaterialsP.Add(material);

		await AssertWaits(isMesh ? mesh : texture, () => GlbLevelBuilder.Build([chair.GameObject_C4P!], false));
	}

	[Test]
	public async Task ASavedObjectWaitsForTheExportOfItsTexture()
	{
		ModelTestGame game = new();
		ITransform chair = game.CreateObject("Chair");
		SceneTestBuilder scene = new(chair);
		ITexture2D texture = CreateTexture(game);
		int number = scene.AddTexture(new ViewerTexture(texture, 0, false));
		int paint = scene.AddMaterial(SceneTestBuilder.White.Replace("\"texture\":-1", $"\"texture\":{number}", StringComparison.Ordinal));
		scene.Draw(chair, chair, new FixedGeometry("Chair", Shape), uint.MaxValue, (0, paint));
		ViewerScene built = scene.Build();

		// The writer itself waits for a thread of its own, which looks the same from outside.
		ObjectModelMaterials materials = new(built, new SceneDescriptionReader(built).Header);
		await AssertWaits(texture, () => materials.GetOrMake(paint, uint.MaxValue));
	}

	/// <summary>
	/// Holds the lock that the export has while it writes an asset.
	/// </summary>
	private static async Task AssertWaits(object asset, Action save)
	{
		SecondThread thread;
		bool isOverTooEarly;
		lock (asset)
		{
			thread = SecondThread.Interrupt(save);
			isOverTooEarly = thread.IsOver;
		}
		Exception? exception = thread.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
		}
	}

	private static ITexture2D CreateTexture(ModelTestGame game)
	{
		ITexture2D texture = game.Collection.CreateTexture2D();
		texture.Width_C28 = 1;
		texture.Height_C28 = 1;
		texture.Format_C28E = TextureFormat.RGBA32;
		texture.MipCount_C28 = 1;
		texture.ImageCount_C28 = 1;
		texture.Dimension_C28 = 2;
		texture.ImageData_C28 = [1, 2, 3, 255];
		return texture;
	}
}
