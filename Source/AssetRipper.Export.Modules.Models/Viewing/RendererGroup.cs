namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Renderers that the browser draws with one call for each part: they have the same mesh and the same look.
/// </summary>
/// <param name="Look">What they have in common.</param>
/// <param name="Order">0 for an ordinary object. Sprites, and texts in a scene with sprites, are drawn in the order of this number, from 1 up.</param>
/// <param name="Instances">The renderers. The ones that the game shows come first.</param>
internal sealed record class RendererGroup(RendererLook Look, int Order, IReadOnlyList<RendererInstance> Instances)
{
	/// <summary>
	/// The number of renderers that the game shows.
	/// </summary>
	public int ShownCount { get; } = Instances.Count(static instance => instance.IsShown);

	/// <summary>
	/// Makes a group and puts its renderers in order.
	/// </summary>
	public static RendererGroup Create(RendererLook look, int order, IEnumerable<RendererInstance> instances)
	{
		return new RendererGroup(look, order, instances.OrderByDescending(static instance => instance.IsShown).ToArray());
	}
}

/// <summary>
/// Everything that two renderers need to have in common to be drawn together.
/// </summary>
/// <param name="Mesh">The number of the mesh.</param>
/// <param name="Parts">The submeshes with their materials.</param>
/// <param name="Lightmap">The number of the light map in the scene, or -1.</param>
/// <param name="IsMirrored">Whether the matrix turns front faces into back faces.</param>
internal readonly record struct RendererLook(int Mesh, RendererParts Parts, int Lightmap, bool IsMirrored);
