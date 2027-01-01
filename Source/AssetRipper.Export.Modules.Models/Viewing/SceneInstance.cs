namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// One mesh at one place of a scene.
/// </summary>
/// <param name="Object">The number of the object that has the renderer.</param>
/// <param name="MatrixObject">The number of the object whose space the vertices are in, or -1 for the space of the scene.</param>
/// <param name="Mesh">The number of the mesh.</param>
/// <param name="IsMirrored">Whether the game turns the triangles around when it draws them.</param>
/// <param name="Color">The color of a sprite, as RGBA bytes. White for everything else.</param>
/// <param name="Flags">Whether something else stands for it.</param>
/// <param name="Parts">The submeshes and the number of the material of each, or -1 for none.</param>
internal readonly record struct SceneInstance(int Object, int MatrixObject, int Mesh, bool IsMirrored, uint Color, ViewerInstanceFlags Flags, IReadOnlyList<(int SubMesh, int Material)> Parts);
