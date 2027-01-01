using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1120;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.RendererData;
using System.Numerics;

namespace AssetRipper.Export.Tests.Lighting;

/// <summary>
/// The values that the lighting data stores for every renderer in a lightmap.
/// </summary>
internal class LightmappedRendererDataTests
{
	private const string OwnMesh = "Own";
	private const string StreamMesh = "Stream";

	[Test]
	[Arguments("2020.3.48f1", null)]
	[Arguments("2022.3.62f3", null)]
	[Arguments("6000.0.79f1", null)]
	[Arguments("2019.4.40f1", OwnMesh)]
	public async Task RendererWithoutAVertexStreamHasNoRealtimeLightmapMeshIfThePlayerWouldSayIt(string version, string? expected)
	{
		LightingTestGame game = new(UnityVersion.Parse(version));
		AddRendererWithMesh(game);

		await Assert.That(GetRealtimeLightmapMesh(game)).IsEqualTo(expected);
	}

	[Test]
	public async Task VertexStreamOfThePlayerIsTheRealtimeLightmapMesh()
	{
		LightingTestGame game = new(UnityVersion.Parse("6000.0.79f1"));
		AddRendererWithMesh(game).EnlightenVertexStreamP = AddMesh(game, StreamMesh);

		await Assert.That(GetRealtimeLightmapMesh(game)).IsEqualTo(StreamMesh);
	}

	/// <summary>
	/// Only a terrain has values of its own here. Unity writes a scale of 1 for everything else.
	/// </summary>
	[Test]
	public async Task RendererHasTheTerrainScaleThatUnityWrites()
	{
		LightingTestGame game = new(UnityVersion.Parse("6000.0.79f1"));
		game.AddRenderer("Floor", 0);

		IRendererData data = game.CreateLightingData().LightmappedRendererData.Single();
		using (Assert.Multiple())
		{
			await Assert.That(data.TerrainDynamicUVST.CastToStruct()).IsEqualTo(new Vector4(1, 1, 0, 0));
			await Assert.That(data.TerrainChunkDynamicUVST.CastToStruct()).IsEqualTo(new Vector4(1, 1, 0, 0));
		}
	}

	private static IMeshRenderer AddRendererWithMesh(LightingTestGame game)
	{
		IMeshRenderer renderer = game.AddRenderer("Floor", 0);
		IMeshFilter filter = game.Level.Add<IMeshFilter>(ClassIDType.MeshFilter);
		filter.GameObject_C2P = renderer.GameObjectP;
		filter.MeshP = AddMesh(game, OwnMesh);
		renderer.GameObjectP!.AddComponent(ClassIDType.MeshFilter, filter);
		return renderer;
	}

	private static IMesh AddMesh(LightingTestGame game, string name)
	{
		IMesh mesh = game.SharedAssets.Add<IMesh>(ClassIDType.Mesh);
		mesh.Name = name;
		return mesh;
	}

	private static string? GetRealtimeLightmapMesh(LightingTestGame game)
	{
		ILightingDataAsset lightingData = game.CreateLightingData();
		return lightingData.LightmappedRendererData.Single().UvMesh.TryGetAsset(lightingData.Collection)?.Name.String;
	}
}
