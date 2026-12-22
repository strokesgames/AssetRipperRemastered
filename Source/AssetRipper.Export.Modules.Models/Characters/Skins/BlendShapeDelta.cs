using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// What one frame of a blend shape changes at one vertex, in Unity's coordinate system.
/// </summary>
/// <param name="Vertex">The index of the vertex in the mesh.</param>
/// <param name="Position">The movement at the full weight of the frame.</param>
/// <param name="Normal">The change of the normal at the full weight of the frame.</param>
internal readonly record struct BlendShapeDelta(int Vertex, Vector3 Position, Vector3 Normal);
