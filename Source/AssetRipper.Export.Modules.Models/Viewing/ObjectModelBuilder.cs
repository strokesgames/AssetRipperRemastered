using AssetRipper.Export.Modules.Models.Characters.Skins;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_224;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using SharpGLTF.Geometry;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using SharpGLTF.Transforms;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Puts an object of a scene and everything below it into a file, see <see cref="ObjectModelWriter"/>.
/// </summary>
internal sealed class ObjectModelBuilder
{
	private readonly ViewerScene scene;
	private readonly int index;
	private readonly SceneDescriptionReader description;
	private readonly ObjectModelMaterials materials;
	/// <summary>
	/// The objects that are in the file.
	/// </summary>
	private readonly Dictionary<int, NodeBuilder> nodes = new();
	/// <summary>
	/// The meshes that several objects can share, or null for one that cannot be read.
	/// </summary>
	private readonly Dictionary<(int Mesh, uint Color, string Parts), IMeshBuilder<MaterialBuilder>?> meshes = new();
	/// <summary>
	/// The vertices of the meshes. Hundreds of objects can have a part of the same combined mesh.
	/// </summary>
	private readonly Dictionary<int, MeshData?> vertices = new();
	private readonly HashSet<GeometrySource> unreadable = [];
	private int count;
	private int lowerDetails;
	private int shadows;
	private int texts;

	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	public ObjectModelBuilder(ViewerScene scene, int index)
	{
		this.scene = scene;
		this.index = index;
		description = new SceneDescriptionReader(scene);
		materials = new ObjectModelMaterials(scene, description.Header);
		AddNodes();
		AddMeshes();
	}

	/// <summary>
	/// The content of the file.
	/// </summary>
	public SceneBuilder Content { get; } = new();

	/// <summary>
	/// Whether the file has no mesh.
	/// </summary>
	public bool IsEmpty => count == 0;

	/// <summary>
	/// Whether at least one mesh is missing because it could not be read.
	/// </summary>
	public bool HasUnreadableMeshes => unreadable.Count > 0;

	private void AddNodes()
	{
		NodeBuilder? parent = null;
		foreach (int ancestor in GetAncestors().Reverse())
		{
			// One matrix for all parents could be skewed, and glTF does not allow that.
			ITransform transform = scene.Objects[ancestor].GetTransform();
			if (GetRotation(transform) != Quaternion.Identity || GetScale(transform) != Vector3.One)
			{
				parent = CreateNode(ancestor, parent, default);
			}
		}

		nodes.Add(index, CreateNode(index, parent, default));
		for (int i = index + 1; i < scene.Objects.Count; i++)
		{
			if (nodes.TryGetValue(scene.Parents[i], out NodeBuilder? node))
			{
				nodes.Add(i, CreateNode(i, node, GetPosition(i)));
			}
		}
		Content.AddNode(nodes[index].Root);
	}

	private IEnumerable<int> GetAncestors()
	{
		for (int i = scene.Parents[index]; i >= 0; i = scene.Parents[i])
		{
			yield return i;
		}
	}

	private NodeBuilder CreateNode(int number, NodeBuilder? parent, Vector3 position)
	{
		string name = scene.Objects[number].Name;
		ITransform transform = scene.Objects[number].GetTransform();
		NodeBuilder node = parent is null ? new NodeBuilder(name) : parent.CreateNode(name);
		node.LocalTransform = new AffineTransform(
			GetScale(transform),
			GlbCoordinateConversion.ToGltfQuaternionConvert(GetRotation(transform)),
			GlbCoordinateConversion.ToGltfVector3Convert(position));
		return node;
	}

	private static Vector3 GetScale(ITransform transform)
	{
		return transform.LocalScale_C4.CastToStruct();
	}

	private static Quaternion GetRotation(ITransform transform)
	{
		Quaternion rotation = transform.LocalRotation_C4.CastToStruct();
		return rotation.LengthSquared() > 0 ? Quaternion.Normalize(rotation) : Quaternion.Identity;
	}

	private Vector3 GetPosition(int number)
	{
		ITransform transform = scene.Objects[number].GetTransform();
		// The place of a RectTransform is not in the game's data, but follows from its anchors.
		return transform is IRectTransform && Matrix4x4.Invert(description.GetWorld(scene.Parents[number]), out Matrix4x4 inverse)
			? Vector3.Transform(description.GetWorld(number).Translation, inverse)
			: transform.LocalPosition_C4.CastToStruct();
	}

	private void AddMeshes()
	{
		List<SceneInstance> instances = description.GetInstances().Where(instance => nodes.ContainsKey(instance.Object)).ToList();
		// A picture with distances is nothing that a program for models could draw.
		texts = instances.RemoveAll(instance => scene.Meshes[instance.Mesh] is TextGeometry);
		// All versions of an object would be at the same place, and so would something that is only there for the shadow of an object.
		// One of these alone was selected on purpose.
		if (instances.Any(static instance => instance.Flags is ViewerInstanceFlags.None))
		{
			lowerDetails = instances.RemoveAll(static instance => instance.Flags.HasFlag(ViewerInstanceFlags.LowerDetail));
			shadows = instances.RemoveAll(static instance => instance.Flags.HasFlag(ViewerInstanceFlags.OnlyShadow));
		}

		foreach (SceneInstance instance in instances)
		{
			NodeBuilder node = nodes[instance.Object];
			if (instance.MatrixObject == instance.Object)
			{
				Add(instance, GetOrMakeMesh(instance), node);
				continue;
			}

			Matrix4x4 vertexSpace = instance.MatrixObject < 0 ? Matrix4x4.Identity : description.GetWorld(instance.MatrixObject);
			Matrix4x4 world = description.GetWorld(instance.Object);
			if (Matrix4x4.Invert(world, out Matrix4x4 inverse))
			{
				// Whoever reads the file turns the triangles below a mirrored node around, like Unity does it for a mirrored renderer.
				Add(instance, MakeMesh(instance, vertexSpace * inverse, instance.IsMirrored != (world.GetDeterminant() < 0)), node);
			}
			else
			{
				// An object without a size can still have vertices that do not depend on it.
				Matrix4x4 place = Matrix4x4.CreateTranslation(-description.GetWorld(index).Translation);
				Add(instance, MakeMesh(instance, vertexSpace * place, instance.IsMirrored), new NodeBuilder(scene.Objects[instance.Object].Name));
			}
		}
	}

	private void Add(SceneInstance instance, IMeshBuilder<MaterialBuilder>? mesh, NodeBuilder node)
	{
		if (mesh is null)
		{
			// The same mesh can be there with the layers of its triangles and without them.
			GeometrySource source = scene.Meshes[instance.Mesh];
			unreadable.Add(source is LayeredGeometry layered ? layered.Source : source);
		}
		else if (!mesh.IsEmpty)
		{
			Content.AddRigidMesh(mesh, node);
			count++;
		}
	}

	private IMeshBuilder<MaterialBuilder>? GetOrMakeMesh(SceneInstance instance)
	{
		(int, uint, string) key = (instance.Mesh, instance.Color, string.Join(' ', instance.Parts));
		if (!meshes.TryGetValue(key, out IMeshBuilder<MaterialBuilder>? mesh))
		{
			mesh = MakeMesh(instance, Matrix4x4.Identity, false);
			meshes.Add(key, mesh);
		}
		return mesh;
	}

	/// <param name="instance">The mesh and its materials.</param>
	/// <param name="matrix">What brings the vertices into the space of the node.</param>
	/// <param name="isTurned">Whether the front of every triangle has to become its back.</param>
	private IMeshBuilder<MaterialBuilder>? MakeMesh(SceneInstance instance, Matrix4x4 matrix, bool isTurned)
	{
		if (GetOrReadVertices(instance.Mesh) is not { } data || !Matrix4x4.Invert(matrix, out Matrix4x4 inverse))
		{
			return null;
		}
		string name = scene.Meshes[instance.Mesh].Name;
		try
		{
			if (isTurned)
			{
				data = data with { ProcessedIndexBuffer = TurnTriangles(data, instance.Parts.Select(part => part.SubMesh).Distinct()) };
			}
			(ISubMesh, MaterialBuilder)[] parts = instance.Parts
				.Select(part => (ToSubMesh(data.SubMeshes[part.SubMesh]), materials.GetOrMake(part.Material, instance.Color)))
				.ToArray();
			IMeshBuilder<MaterialBuilder> mesh = GlbSubMeshBuilder.BuildSubMeshes(parts, false, data, matrix, inverse);
			mesh.Name = name;
			return mesh;
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Export, $"The mesh '{name}' is not in the saved object, because its triangles are damaged.", ex);
			return null;
		}
	}

	private MeshData? GetOrReadVertices(int mesh)
	{
		if (!vertices.TryGetValue(mesh, out MeshData? result))
		{
			result = ReadVertices(scene.Meshes[mesh]);
			vertices.Add(mesh, result);
		}
		return result;
	}

	private static MeshData? ReadVertices(GeometrySource source)
	{
		try
		{
			if (source.TryRead(out MeshData data))
			{
				// The viewer shows no vertex colors, because many games keep other values in them.
				return MeshPreparation.RepairDirections(data with { Tangents = null, Colors = null, Skin = null, BindPose = null });
			}
			Logger.Warning(LogCategory.Export, $"The mesh '{source.Name}' is not in the saved object, because it has no vertices.");
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Export, $"The mesh '{source.Name}' is not in the saved object, because it could not be read.", ex);
		}
		return null;
	}

	/// <summary>
	/// Lets the front of every triangle be its back.
	/// </summary>
	private static uint[] TurnTriangles(MeshData data, IEnumerable<int> subMeshes)
	{
		uint[] result = data.ProcessedIndexBuffer.ToArray();
		foreach (int subMesh in subMeshes)
		{
			// Backwards, every triangle or quad has the other direction.
			result.AsSpan(data.SubMeshes[subMesh].FirstIndex, data.SubMeshes[subMesh].IndexCount).Reverse();
		}
		return result;
	}

	private static ISubMesh ToSubMesh(SubMeshData data)
	{
		SubMesh_2017_3 result = new();
		data.CopyTo(result, IndexFormat.UInt32);
		return result;
	}

	/// <summary>
	/// Says what is not in the file.
	/// </summary>
	/// <returns>Sentences for a person, or null when nothing is missing.</returns>
	public string? GetNote()
	{
		List<string> sentences = [];
		if (unreadable.Count > 0)
		{
			sentences.Add(unreadable.Count == 1 ? "One mesh could not be read and is missing." : $"{unreadable.Count} meshes could not be read and are missing.");
		}
		if (materials.UnreadableTextures > 0)
		{
			sentences.Add(materials.UnreadableTextures == 1 ? "One texture could not be read and is missing." : $"{materials.UnreadableTextures} textures could not be read and are missing.");
		}
		if (lowerDetails > 0)
		{
			sentences.Add(lowerDetails == 1 ? "One version with less detail was left out." : $"{lowerDetails} versions with less detail were left out.");
		}
		if (shadows > 0)
		{
			sentences.Add(shadows == 1 ? "One object that only casts a shadow was left out." : $"{shadows} objects that only cast a shadow were left out.");
		}
		if (texts > 0)
		{
			sentences.Add(texts == 1 ? "One text was left out." : $"{texts} texts were left out.");
		}
		string[] kinds = description.Header.GetProperty("missing"u8).EnumerateArray()
			.Where(missing => missing.GetProperty("objects"u8).EnumerateArray().Any(number => nodes.ContainsKey(number.GetInt32())))
			.Select(missing => MissingParts.GetDescription(missing.GetProperty("kind"u8).GetString()!))
			.ToArray();
		if (kinds.Length > 0)
		{
			sentences.Add($"The viewer cannot draw everything, so this is not in the file: {string.Join(", ", kinds)}.");
		}
		return sentences.Count == 0 ? null : string.Join(' ', sentences);
	}
}
