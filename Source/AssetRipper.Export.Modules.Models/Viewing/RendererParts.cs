namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The submeshes that a renderer draws, each with the number of a material. Two of these are equal when they have the same content.
/// </summary>
/// <param name="items">The numbers of a submesh and a material. The material is -1 when the game has none there.</param>
internal readonly struct RendererParts(params (int SubMesh, int Material)[] items) : IEquatable<RendererParts>
{
	/// <summary>
	/// The numbers of a submesh and a material.
	/// </summary>
	public IReadOnlyList<(int SubMesh, int Material)> Items => items ?? [];

	/// <summary>
	/// Gives the submeshes their materials.
	/// </summary>
	/// <remarks>
	/// Unity draws the last submesh again for each material that is left over. It does not draw a submesh for which there is no place in the list of materials.
	/// A part with a material that draws nothing is left out.
	/// </remarks>
	/// <param name="subMeshes">The submeshes of the renderer.</param>
	/// <param name="materials">The numbers of its materials.</param>
	public static RendererParts Create(IReadOnlyList<int> subMeshes, IReadOnlyList<int> materials)
	{
		if (subMeshes.Count == 0)
		{
			return default;
		}
		return new RendererParts(materials
			.Select((material, i) => (subMeshes[Math.Min(i, subMeshes.Count - 1)], material))
			.Where(static part => part.material != SceneMaterials.Invisible)
			.ToArray());
	}

	/// <summary>
	/// Leaves out some of the submeshes.
	/// </summary>
	/// <param name="isDrawn">Whether a submesh stays.</param>
	public RendererParts Keep(Func<int, bool> isDrawn)
	{
		return new RendererParts(Items.Where(part => isDrawn(part.SubMesh)).ToArray());
	}

	/// <inheritdoc/>
	public bool Equals(RendererParts other)
	{
		return Items.SequenceEqual(other.Items);
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj)
	{
		return obj is RendererParts other && Equals(other);
	}

	/// <inheritdoc/>
	public override int GetHashCode()
	{
		HashCode hash = new();
		foreach ((int SubMesh, int Material) part in Items)
		{
			hash.Add(part);
		}
		return hash.ToHashCode();
	}
}
