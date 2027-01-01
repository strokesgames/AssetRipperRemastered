using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Export.Tests.Models.Characters.Skins;
using AssetRipper.Export.Tests.Models.Viewing.Geometry;
using AssetRipper.Export.Tests.Models.Viewing.Scene;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace AssetRipper.Export.Tests.Models.Viewing.Materials;

/// <summary>
/// The layers of a texture array that the panel lists for an object.
/// </summary>
internal class TextureLayersTests
{
	/// <summary>
	/// The numbers in the mesh are 3, 5, -2 and 0. In a damaged file, the array can have any depth.
	/// </summary>
	[Test]
	[Arguments(8, "0, 3, 5")]
	[Arguments(4, "0, 3")]
	[Arguments(1, "0")]
	[Arguments(0, "0")]
	[Arguments(-5, "0")]
	[Arguments(int.MaxValue, "0, 3, 5")]
	public async Task OnlyLayersThatExistAreListed(int depth, string expected)
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1).Depth = depth;
		IMesh mesh = game.CreateLayeredMesh(3, 5, -2, 0);
		IMeshRenderer renderer = game.AddMesh(game.CreateObject("Room"), mesh, wood.Material);

		IReadOnlyList<int> layers = new TextureLayers(renderer, mesh).Find(0, MaterialReader.Read(wood.Material));

		// The material that the viewer draws them with is asked for the same thing.
		IEnumerable<int> drawn = new[] { 0, 3, 5 }.Select(layer => MaterialReader.Read(wood.Material, layer).Texture!.Value.Layer).Distinct();
		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", layers)).IsEqualTo(expected);
			await Assert.That(string.Join(", ", drawn)).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// An object can have hundreds of materials, and reading a large mesh for each one takes seconds.
	/// </summary>
	[Test]
	public async Task TheMeshIsReadOnce()
	{
		ModelTestGame game = new();
		MaterialTestGame wood = new(game.Collection);
		wood.SetAtlas(6, 1);
		IMesh mesh = game.CreateLayeredMesh([1, 2], [1, 2, 3]);
		IMeshRenderer renderer = game.AddMesh(game.CreateObject("Room"), mesh, wood.Material, wood.Material);
		ViewerMaterial look = MaterialReader.Read(wood.Material);
		TextureLayers layers = new(renderer, mesh);

		IReadOnlyList<int> first = layers.Find(0, look);
		mesh.VertexData.VertexCount = uint.MaxValue / 4;
		IReadOnlyList<int> second = layers.Find(1, look);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", first)).IsEqualTo("1");
			await Assert.That(string.Join(", ", second)).IsEqualTo("2, 3");
			await Assert.That(string.Join(", ", new TextureLayers(renderer, mesh).Find(1, look))).IsEqualTo("6").Because("this one cannot read the mesh any more");
		}
	}
}
