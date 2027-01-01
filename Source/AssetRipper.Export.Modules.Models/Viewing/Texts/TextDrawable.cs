using AssetRipper.SourceGenerated.Classes.ClassID_25;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// A text with everything that the viewer needs to draw it. Its letters are in the space of its object.
/// </summary>
/// <param name="Text">The text.</param>
/// <param name="Renderer">Its renderer, or null for one on a canvas.</param>
/// <param name="Geometry">Its letters.</param>
/// <param name="Parts">The number of the material for each submesh of the letters.</param>
/// <param name="Alpha">What the groups of the canvas above it multiply its alpha with, else 1.</param>
/// <param name="SortingLayer">The place of its sorting layer in the order of all layers, from the renderer or the canvas.</param>
/// <param name="SortingOrder">Its order in the sorting layer, from the renderer or the canvas.</param>
internal sealed record class TextDrawable(
	ViewerText Text,
	IRenderer? Renderer,
	TextGeometry Geometry,
	RendererParts Parts,
	float Alpha,
	int SortingLayer,
	int SortingOrder);
