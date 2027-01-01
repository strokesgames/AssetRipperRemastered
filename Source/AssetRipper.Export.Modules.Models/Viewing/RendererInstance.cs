using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// One renderer of the scene that the browser can draw.
/// </summary>
/// <param name="Object">The number of its object.</param>
/// <param name="MatrixObject">The number of the object whose matrix it uses, or -1 when its vertices are already in the space of the scene.</param>
/// <param name="IsShown">Whether the game shows it.</param>
/// <param name="LightmapPlace">The scale and offset of its place in the light map.</param>
/// <param name="Color">The color of a sprite, otherwise white.</param>
/// <param name="Flags">Whether something else stands for it.</param>
internal readonly record struct RendererInstance(int Object, int MatrixObject, bool IsShown, Vector4 LightmapPlace, Vector4 Color, ViewerInstanceFlags Flags);
