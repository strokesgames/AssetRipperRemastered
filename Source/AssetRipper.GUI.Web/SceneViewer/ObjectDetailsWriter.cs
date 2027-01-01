using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_21;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Classes.ClassID_48;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using AssetRipper.SourceGenerated.Subclasses.UnityTexEnv;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Writes everything that the panel shows about one object.
/// </summary>
internal static class ObjectDetailsWriter
{
	private const string DefaultTag = "Untagged";
	private const int ColorChannels = 4;

	/// <summary>
	/// Writes one JSON object.
	/// </summary>
	/// <param name="writer">The answer.</param>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	/// <param name="assemblyManager">The assemblies of the game, for the fields of scripts.</param>
	public static void Write(Utf8JsonWriter writer, ViewerScene scene, int index, IAssemblyManager assemblyManager)
	{
		IGameObject gameObject = scene.Objects[index];
		AssetLinks links = new(scene);

		writer.WriteStartObject();
		writer.WriteNumber("index"u8, index);
		writer.WriteString("name"u8, AssetLinks.Shorten(gameObject.Name));
		int root = WriteAncestors(writer, scene, index);
		writer.WriteBoolean("on"u8, ObjectVisibility.IsActive(scene, index));
		writer.WriteString("why"u8, ObjectVisibility.FindReason(scene, index));
		writer.WriteNumber("layer"u8, gameObject.Layer);
		writer.WriteString("tag"u8, gameObject.TagString.IsEmpty ? DefaultTag : AssetLinks.Shorten(gameObject.TagString));
		writer.WriteString("url"u8, links.GetUrl(gameObject));

		writer.WriteStartObject("root"u8);
		writer.WriteNumber("index"u8, root);
		writer.WriteString("name"u8, AssetLinks.Shorten(scene.Objects[root].Name));
		writer.WriteBoolean("skinned"u8, HasSkinnedMesh(scene, root));
		writer.WriteEndObject();

		writer.WritePropertyName("components"u8);
		new ComponentDetailsWriter(writer, links, assemblyManager).Write(gameObject);

		IRenderer? renderer = gameObject.TryGetComponent<IRenderer>();
		WriteMesh(writer, links, (renderer as ISkinnedMeshRenderer)?.MeshP ?? gameObject.TryGetComponent<IMeshFilter>()?.MeshP);
		WriteMaterials(writer, links, renderer);
		writer.WriteEndObject();
	}

	/// <summary>
	/// Writes the numbers of the objects above, from the top to the parent.
	/// </summary>
	/// <returns>The number of the object at the top.</returns>
	private static int WriteAncestors(Utf8JsonWriter writer, ViewerScene scene, int index)
	{
		Stack<int> ancestors = new();
		for (int parent = scene.Parents[index]; parent >= 0; parent = scene.Parents[parent])
		{
			ancestors.Push(parent);
		}

		writer.WriteStartArray("ancestors"u8);
		foreach (int ancestor in ancestors)
		{
			writer.WriteNumberValue(ancestor);
		}
		writer.WriteEndArray();
		return ancestors.TryPeek(out int top) ? top : index;
	}

	/// <summary>
	/// Whether there is a character at or below an object, so that a file with skeletons makes sense.
	/// </summary>
	private static bool HasSkinnedMesh(ViewerScene scene, int root)
	{
		foreach (PosedGeometry geometry in scene.Meshes.OfType<PosedGeometry>())
		{
			for (int index = scene.IndexOf(geometry.Renderer.GameObject_C2P); index >= 0; index = scene.Parents[index])
			{
				if (index == root)
				{
					return true;
				}
			}
		}
		return false;
	}

	private static void WriteMesh(Utf8JsonWriter writer, AssetLinks links, IMesh? mesh)
	{
		if (mesh is null)
		{
			writer.WriteNull("mesh"u8);
			return;
		}
		writer.WriteStartObject("mesh"u8);
		writer.WriteString("name"u8, AssetLinks.Shorten(mesh.Name));
		writer.WriteString("url"u8, links.GetUrl(mesh));
		writer.WriteNumber("vertices"u8, uint.Max(mesh.VertexData.VertexCount, mesh.CompressedMesh.Vertices.NumItems / 3));
		writer.WriteNumber("triangles"u8, mesh.SubMeshes.Sum(CountTriangles));
		writer.WriteEndObject();
	}

	private static long CountTriangles(ISubMesh subMesh)
	{
		return subMesh.GetTopology() switch
		{
			MeshTopology.Triangles => subMesh.IndexCount / 3,
			MeshTopology.TriangleStrip => long.Max(0, subMesh.IndexCount - 2L),
			MeshTopology.Quads => subMesh.IndexCount / 4 * 2L,
			_ => 0,
		};
	}

	private static void WriteMaterials(Utf8JsonWriter writer, AssetLinks links, IRenderer? renderer)
	{
		writer.WriteStartArray("materials"u8);
		foreach (IMaterial material in renderer?.Materials_C25P.WhereNotNull() ?? [])
		{
			ViewerMaterial look = renderer is ISpriteRenderer sprite
				? MaterialReader.ReadForSprite(material, sprite.SpriteP?.TryGetTexture())
				: MaterialReader.Read(material);
			WriteMaterial(writer, links, material, look);
		}
		writer.WriteEndArray();
	}

	private static void WriteMaterial(Utf8JsonWriter writer, AssetLinks links, IMaterial material, ViewerMaterial look)
	{
		writer.WriteStartObject();
		writer.WriteString("name"u8, AssetLinks.Shorten(material.Name));
		writer.WriteString("url"u8, links.GetUrl(material));

		if (material.Shader_C21P is { } shader)
		{
			writer.WriteStartObject("shader"u8);
			writer.WriteString("name"u8, AssetLinks.Shorten(look.Shader.Length > 0 ? look.Shader : shader.GetBestName()));
			writer.WriteString("url"u8, links.GetUrl(shader));
			writer.WriteEndObject();
		}
		else
		{
			writer.WriteNull("shader"u8);
		}

		writer.WriteStartArray("color"u8);
		for (int i = 0; i < ColorChannels; i++)
		{
			writer.WriteNumberValue(ViewerFormat.Finite(look.Color[i]));
		}
		writer.WriteEndArray();
		writer.WriteString("colorProperty"u8, look.ColorProperty);
		writer.WriteString("textureProperty"u8, look.TextureProperty);

		writer.WriteStartArray("textures"u8);
		foreach ((Utf8String property, IUnityTexEnv environment) in material.GetTextureProperties())
		{
			if (AssetLinks.Find(material.Collection, environment.Texture.FileID, environment.Texture.PathID) is { } texture)
			{
				writer.WriteStartObject();
				writer.WriteString("property"u8, AssetLinks.Shorten(property));
				writer.WriteString("name"u8, AssetLinks.Shorten(texture.GetBestName()));
				writer.WriteString("url"u8, links.GetUrl(texture));
				writer.WriteEndObject();
			}
		}
		writer.WriteEndArray();
		writer.WriteEndObject();
	}
}
