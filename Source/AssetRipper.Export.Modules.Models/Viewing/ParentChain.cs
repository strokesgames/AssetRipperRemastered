using AssetRipper.SourceGenerated.Classes.ClassID_4;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Goes from an object up to the top of its hierarchy.
/// </summary>
internal static class ParentChain
{
	/// <summary>
	/// The object and all its parents, the object first.
	/// </summary>
	/// <remarks>
	/// In a damaged file, objects can be parents of each other. No object comes twice, so this always ends.
	/// </remarks>
	public static IEnumerable<ITransform> GetWithParents(this ITransform transform)
	{
		HashSet<ITransform> visited = new(ReferenceEqualityComparer.Instance);
		for (ITransform? current = transform; current is not null && visited.Add(current); current = current.Father_C4P)
		{
			yield return current;
		}
	}
}
