using AssetRipper.SourceGenerated.Classes.ClassID_25;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// A renderer with everything that the viewer needs to draw it.
/// </summary>
/// <param name="Renderer">The renderer.</param>
/// <param name="Object">The number of its object.</param>
/// <param name="MatrixObject">The number of the object whose matrix it uses, or -1 when its vertices are already in the space of the scene.</param>
/// <param name="Source">Its mesh.</param>
/// <param name="Parts">The submeshes with their materials.</param>
/// <param name="LightmapPlace">The scale and offset of its place in the light map.</param>
/// <param name="IsMirrored">Whether front faces become back faces on the way into the scene.</param>
internal sealed record class Drawable(
	IRenderer Renderer,
	int Object,
	int MatrixObject,
	GeometrySource Source,
	RendererParts Parts,
	Vector4 LightmapPlace,
	bool IsMirrored);
