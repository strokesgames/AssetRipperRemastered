using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Gives all primitives of a mesh the same number of morph targets.
/// </summary>
/// <remarks>
/// SharpGLTF writes as many targets for a primitive as were touched. When a blend shape moves only one material of a mesh, the
/// primitives get different numbers. glTF forbids that, and SharpGLTF's validation does not notice.
/// </remarks>
internal static class MorphTargetCounts
{
	/// <param name="mesh">A mesh whose deltas are all set.</param>
	/// <param name="targetCount">The number of targets that every primitive needs, see <see cref="BlendShapeLayout.TargetCount"/>.</param>
	/// <returns>
	/// False when no target moves any vertex. SharpGLTF then writes no targets at all, and weights for them make the file
	/// invalid. So such a mesh has to be treated like one without blend shapes.
	/// </returns>
	public static bool TryEqualize(IMeshBuilder<MaterialBuilder> mesh, int targetCount)
	{
		foreach (IPrimitiveReader<MaterialBuilder> primitive in mesh.Primitives)
		{
			if (primitive.MorphTargets.Count < targetCount)
			{
				// Using the last target creates all of them. A delta of zero changes no vertex.
				((IPrimitiveBuilder)primitive).SetVertexDelta(targetCount - 1, 0, default, default);
			}
		}
		return mesh.Primitives.SelectMany(primitive => primitive.MorphTargets).Any(MovesAnything);
	}

	private static bool MovesAnything(IPrimitiveMorphTargetReader target)
	{
		return target.GetTargetIndices().Any(index => !target.GetVertexDelta(index).Geometry.Equals(default(VertexGeometryDelta)));
	}
}
