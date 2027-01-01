using AssetRipper.SourceGenerated.Classes.ClassID_137;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_212;
using AssetRipper.SourceGenerated.Classes.ClassID_213;
using AssetRipper.SourceGenerated.Classes.ClassID_23;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_33;
using AssetRipper.SourceGenerated.Classes.ClassID_43;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.SubMesh;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the renderers that the viewer can draw, whether the game shows them or not.
/// </summary>
/// <param name="walk">The objects of the scene.</param>
/// <param name="materials">Gets the numbers of the materials.</param>
internal sealed class DrawableFinder(SceneWalk walk, SceneMaterials materials)
{
	/// <summary>
	/// The place in the light map of something that has the whole one.
	/// </summary>
	private static readonly Vector4 WholeLightmap = new(1, 1, 0, 0);

	/// <summary>
	/// The places of root bones, which can be outside of the scene.
	/// </summary>
	private readonly ScenePlaceFinder places = new();

	/// <summary>
	/// Goes through all objects in the order of their numbers.
	/// </summary>
	public IEnumerable<Drawable> Find()
	{
		for (int i = 0; i < walk.Count; i++)
		{
			if (walk.IsOnScreen(i) || (walk.Flags[i] & ViewerObjectFlags.Renderer) == 0)
			{
				continue;
			}
			foreach (IRenderer renderer in walk.Components[i].OfType<IRenderer>())
			{
				if (Create(i, renderer) is { Parts.Items.Count: > 0 } drawable)
				{
					yield return drawable;
				}
			}
		}
	}

	private Drawable? Create(int index, IRenderer renderer)
	{
		return renderer switch
		{
			ISpriteRenderer { SpriteP: { } sprite } spriteRenderer => CreateSprite(index, spriteRenderer, sprite),
			ISkinnedMeshRenderer { MeshP: { } mesh } skinned when mesh.HasAnyVertices() => CreateSkinnedMesh(index, skinned, mesh),
			IMeshRenderer when FindMesh(index) is { } mesh && mesh.HasAnyVertices() => CreateMesh(index, renderer, mesh),
			_ => null,
		};
	}

	private IMesh? FindMesh(int index)
	{
		return walk.Components[index].OfType<IMeshFilter>().FirstOrDefault()?.MeshP;
	}

	private Drawable CreateMesh(int index, IRenderer renderer, IMesh mesh)
	{
		MeshGeometry source = new(mesh);
		int[] subset = GetCombinedSubMeshes(renderer);
		if (subset.Length == 0)
		{
			RendererParts parts = GetParts(renderer, mesh, Enumerable.Range(0, mesh.SubMeshes.Count));
			return new Drawable(renderer, index, index, source, parts, GetLightmapPlace(renderer), IsMirrored(index));
		}

		// Unity moved the vertices into the space of the object below which it combined the meshes, and there is usually none.
		// It also turned mirrored triangles around, and put the place in the light map into the coordinates of the vertices.
		int root = walk.IndexOf(renderer.StaticBatchRoot_C25P);
		RendererParts combinedParts = GetParts(renderer, mesh, subset.Where(subMesh => subMesh >= 0 && subMesh < mesh.SubMeshes.Count));
		return new Drawable(renderer, index, root, source, combinedParts, WholeLightmap, root >= 0 && IsMirrored(root));
	}

	private Drawable CreateSkinnedMesh(int index, ISkinnedMeshRenderer renderer, IMesh mesh)
	{
		RendererParts parts = GetParts(renderer, mesh, Enumerable.Range(0, mesh.SubMeshes.Count));
		return new Drawable(renderer, index, -1, new PosedGeometry(renderer), parts, GetLightmapPlace(renderer), IsMirrored(index, renderer, mesh));
	}

	private Drawable? CreateSprite(int index, ISpriteRenderer renderer, ISprite sprite)
	{
		SpriteGeometry source = SpriteGeometry.Create(renderer, sprite);
		if (source.IsEmpty)
		{
			return null;
		}
		int material = materials.GetSpriteMaterial(renderer.MaterialsP.FirstOrDefault(), sprite.TryGetTexture());
		return new Drawable(renderer, index, index, source, RendererParts.Create([0], [material]), WholeLightmap, IsMirrored(index));
	}

	private RendererParts GetParts(IRenderer renderer, IMesh mesh, IEnumerable<int> subMeshes)
	{
		return RendererParts.Create(subMeshes.ToArray(), renderer.Materials_C25P.Select(materials.GetMaterial).ToArray())
			.Keep(subMesh => HasTriangles(mesh.SubMeshes[subMesh]));
	}

	/// <summary>
	/// Whether the viewer can draw a submesh. It has no lines and no points.
	/// </summary>
	public static bool HasTriangles(ISubMesh subMesh)
	{
		return subMesh.IndexCount > 0 && subMesh.GetTopology() is MeshTopology.Triangles or MeshTopology.TriangleStrip or MeshTopology.Quads;
	}

	/// <summary>
	/// Gets the submeshes that a renderer has in a mesh that Unity made from many others.
	/// </summary>
	/// <returns>The numbers of the submeshes. Empty when the mesh belongs to the renderer.</returns>
	private static int[] GetCombinedSubMeshes(IRenderer renderer)
	{
		if (renderer.Has_SubsetIndices_C25())
		{
			return renderer.SubsetIndices_C25.Select(index => index > int.MaxValue ? -1 : (int)index).ToArray();
		}
		return renderer.Has_StaticBatchInfo_C25()
			? Enumerable.Range(renderer.StaticBatchInfo_C25.FirstSubMesh, renderer.StaticBatchInfo_C25.SubMeshCount).ToArray()
			: [];
	}

	private static Vector4 GetLightmapPlace(IRenderer renderer)
	{
		return renderer.LightmapTilingOffset_C25.CastToStruct();
	}

	private bool IsMirrored(int index)
	{
		return walk.Places[index].World.GetDeterminant() < 0;
	}

	/// <summary>
	/// Whether Unity turns the triangles of a character around.
	/// </summary>
	/// <remarks>
	/// It calculates the vertices in the space of the root bone, so the scale of that one counts, and not the one of the object with the renderer.
	/// </remarks>
	private bool IsMirrored(int index, ISkinnedMeshRenderer renderer, IMesh mesh)
	{
		return renderer.RootBoneP is { } root && renderer.BonesP.Count > 0 && mesh.BindPose.Count > 0
			? places.Find(root).World.GetDeterminant() < 0
			: IsMirrored(index);
	}
}
