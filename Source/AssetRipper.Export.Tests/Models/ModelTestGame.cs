using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ChannelInfo;
using SharpGLTF.Schema2;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// A small in-memory game with prefabs and scenes, to look at the GLB files that are made from them.
/// </summary>
internal sealed class ModelTestGame
{
	private const string OutputPath = "/output";

	private readonly ProcessedAssetCollection hierarchies;

	public ModelTestGame() : this(UnityVersion.Parse("2022.3.62f3"))
	{
	}

	public ModelTestGame(UnityVersion version)
	{
		Collection = AssetCreator.CreateCollection(version);
		hierarchies = ((GameBundle)Collection.Bundle).AddNewProcessedCollection("Hierarchies", version);
	}

	/// <summary>
	/// The collection that holds every asset of the game.
	/// </summary>
	public ProcessedAssetCollection Collection { get; }

	/// <summary>
	/// Adds a GameObject with a Transform. Rotation and scale are neutral when they are left out.
	/// </summary>
	public ITransform CreateObject(string name, ITransform? parent = null, Vector3 position = default, Quaternion? rotation = null, Vector3? scale = null)
	{
		IGameObject gameObject = Collection.CreateGameObject();
		gameObject.Name = name;
		gameObject.SetIsActive(true);
		ITransform transform = Collection.CreateTransform();
		transform.LocalPosition_C4.CopyValues(position);
		transform.LocalRotation_C4.CopyValues(rotation ?? Quaternion.Identity);
		transform.LocalScale_C4.CopyValues(scale ?? Vector3.One);
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return transform;
	}

	/// <summary>
	/// Adds a component that was made with one of the Create methods of <see cref="AssetCreator"/>.
	/// </summary>
	public static T AddComponent<T>(ITransform transform, ClassIDType classID, T component) where T : IComponent
	{
		IGameObject gameObject = transform.GameObject_C4P!;
		component.GameObject_C2P = gameObject;
		gameObject.AddComponent(classID, component);
		return component;
	}

	/// <summary>
	/// Adds a mesh in the uncompressed layout, so that every value survives exactly.
	/// </summary>
	public IMesh CreateMesh(string name, MeshData data)
	{
		IMesh mesh = Collection.CreateMesh();
		mesh.Name = name;

		VertexDataBlob blob = VertexDataBlob.Create(data, Collection.Version, Collection.EndianType);
		mesh.VertexData.Data = blob.Data;
		mesh.VertexData.VertexCount = (uint)blob.VertexCount;
		mesh.VertexData.Channels!.Clear();
		foreach (ChannelInfo channel in blob.Channels)
		{
			mesh.VertexData.Channels.AddNew().CopyValues(channel);
		}

		mesh.SetIndexFormat(IndexFormat.UInt32);
		mesh.IndexBuffer = data.ProcessedIndexBuffer.SelectMany(BitConverter.GetBytes).ToArray();
		foreach (SubMeshData subMesh in data.SubMeshes)
		{
			subMesh.CopyTo(mesh.SubMeshes.AddNew(), IndexFormat.UInt32);
		}
		foreach (Matrix4x4 bindPose in data.BindPose ?? [])
		{
			mesh.BindPose.AddNew().CopyValues(bindPose);
		}
		return mesh;
	}

	/// <summary>
	/// Shows a mesh on an object through a MeshFilter and a MeshRenderer.
	/// </summary>
	public IMeshRenderer AddMesh(ITransform transform, IMesh mesh)
	{
		IMeshFilter filter = AddComponent(transform, ClassIDType.MeshFilter, Collection.CreateMeshFilter());
		filter.MeshP = mesh;
		return AddComponent(transform, ClassIDType.MeshRenderer, Collection.CreateMeshRenderer());
	}

	/// <summary>
	/// Shows a mesh on an object through a SkinnedMeshRenderer.
	/// </summary>
	public ISkinnedMeshRenderer AddSkinnedMesh(ITransform transform, IMesh mesh, params ITransform?[] bones)
	{
		ISkinnedMeshRenderer renderer = AddComponent(transform, ClassIDType.SkinnedMeshRenderer, Collection.CreateSkinnedMeshRenderer());
		renderer.Enabled = true;
		renderer.MeshP = mesh;
		renderer.BonesP.AddRange(bones);
		return renderer;
	}

	/// <summary>
	/// A mesh with one submesh that uses every vertex in order.
	/// </summary>
	public static MeshData CreateTriangles(params Vector3[] vertices)
	{
		uint[] indices = Enumerable.Range(0, vertices.Length).Select(i => (uint)i).ToArray();
		SubMeshData subMesh = new(0, 0, 0, indices.Length, indices.Length / 3, vertices.Length, MeshTopology.Triangles, default);
		return new MeshData(vertices, null, null, null, null, null, null, null, null, null, null, null, null, null, indices, [subMesh]);
	}

	/// <summary>
	/// Makes a prefab of an object and everything below it.
	/// </summary>
	public PrefabHierarchyObject CreatePrefab(ITransform root)
	{
		return PrefabHierarchyObject.Create(hierarchies, root.GameObject_C4P!, hierarchies.CreatePrefabInstance());
	}

	/// <summary>
	/// Makes a scene of every object that exists so far.
	/// </summary>
	public SceneHierarchyObject CreateScene(string name)
	{
		SceneDefinition scene = SceneDefinition.FromName(name);
		scene.AddCollection(Collection);
		return SceneHierarchyObject.Create(hierarchies, scene);
	}

	/// <summary>
	/// Exports the primary content of the game.
	/// </summary>
	public VirtualFileSystem Export(FullConfiguration? settings = null)
	{
		settings ??= new();
		settings.ExportRootPath = OutputPath;
		GameData gameData = new((GameBundle)Collection.Bundle, Collection.Version, new BaseManager((s) => { }), null);
		VirtualFileSystem fileSystem = new();
		PrimaryContentExporter.CreateDefault(gameData, settings).Export(gameData.GameBundle, settings, fileSystem);
		return fileSystem;
	}

	/// <summary>
	/// The bytes of the one exported GLB file with this name.
	/// </summary>
	public static byte[] ReadModelBytes(VirtualFileSystem fileSystem, string name)
	{
		string path = fileSystem.Directory.GetFiles(OutputPath, "*.glb", System.IO.SearchOption.AllDirectories).Single(file => Path.GetFileNameWithoutExtension(file) == name);
		return fileSystem.File.ReadAllBytes(path);
	}

	/// <summary>
	/// Reads the one exported GLB file with this name, with validation.
	/// </summary>
	public static ModelRoot ReadModel(VirtualFileSystem fileSystem, string name)
	{
		return ModelRoot.ReadGLB(new MemoryStream(ReadModelBytes(fileSystem, name)));
	}
}
