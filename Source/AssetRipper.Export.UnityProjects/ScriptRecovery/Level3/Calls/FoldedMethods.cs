using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// The methods at one address, sorted so that a call only has to look at the ones that it can mean.
/// </summary>
/// <remarks>
/// An empty method shares its address with thousands of others. Most of them belong to types that have nothing to do with the object that
/// a call passes, and all methods that take their arguments in the same places read the same values.
/// </remarks>
internal sealed class FoldedMethods
{
	private readonly Dictionary<ManagedType, List<ManagedMethod>> constructors = [];

	/// <summary>
	/// The methods whose arguments are in known places, by these places.
	/// </summary>
	public ImmutableArray<FoldedMethodGroup> Groups { get; }

	/// <summary>
	/// The methods for which that is not known.
	/// </summary>
	public ImmutableArray<ManagedMethod> Unplaced { get; }

	/// <summary>
	/// Sorts methods.
	/// </summary>
	/// <param name="methods">The methods at the address, in metadata order.</param>
	/// <param name="getPlacement">Where a method takes its arguments, or null if that is not known.</param>
	public FoldedMethods(ImmutableArray<ManagedMethod> methods, Func<ManagedMethod, MethodPlacement?> getPlacement)
	{
		Dictionary<string, FoldedMethodGroup> groups = new(StringComparer.Ordinal);
		ImmutableArray<ManagedMethod>.Builder unplaced = ImmutableArray.CreateBuilder<ManagedMethod>();
		foreach (ManagedMethod method in methods)
		{
			if (method.IsInstanceConstructor)
			{
				if (!constructors.TryGetValue(method.Owner, out List<ManagedMethod>? list))
				{
					list = [];
					constructors.Add(method.Owner, list);
				}
				list.Add(method);
			}
			if (getPlacement(method) is not { } placement)
			{
				unplaced.Add(method);
				continue;
			}
			string key = GetKey(method, placement);
			if (!groups.TryGetValue(key, out FoldedMethodGroup? group))
			{
				group = new FoldedMethodGroup(placement, method.HasThis);
				groups.Add(key, group);
			}
			group.Add(method);
		}
		Groups = [.. groups.Values];
		Unplaced = unplaced.ToImmutable();
	}

	/// <summary>
	/// The constructors of a class among them.
	/// </summary>
	public IReadOnlyList<ManagedMethod> GetConstructors(ManagedType type)
	{
		return constructors.TryGetValue(type, out List<ManagedMethod>? list) ? list : [];
	}

	/// <summary>
	/// What two methods have in common that read the same arguments. A structure is read leaf by leaf, and an address is read as that of a
	/// location of a type, so these types are a part of it.
	/// </summary>
	private static string GetKey(ManagedMethod method, MethodPlacement placement)
	{
		IEnumerable<string> arguments = placement.Arguments.Select(a => a.Type.Kind is ManagedTypeKind.Struct or ManagedTypeKind.ByReference
			? a.Type.ToString()
			: $"{a.Pieces[0].Location.Register} {a.Pieces[0].Location.StackOffset} {a.Pieces[0].Size}");
		return $"{method.HasThis} {placement.MethodInfo} {string.Join(", ", arguments)}";
	}
}
