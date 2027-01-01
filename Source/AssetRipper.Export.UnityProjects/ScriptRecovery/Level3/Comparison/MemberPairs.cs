using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Members of one build whose counterparts in another build have other names.
/// </summary>
/// <remarks>
/// A member without a counterpart can be here too, so that nobody takes one with the same name for it.
/// </remarks>
internal sealed class MemberPairs
{
	private readonly Dictionary<IMetadataMember, IMetadataMember?> counterparts = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The number of members with a counterpart.
	/// </summary>
	public int Count => counterparts.Values.Count(c => c is not null);

	/// <summary>
	/// The members and their counterparts. Those without one have null.
	/// </summary>
	public IEnumerable<KeyValuePair<IMetadataMember, IMetadataMember?>> All => counterparts;

	/// <summary>
	/// Whether something is known about a member.
	/// </summary>
	public bool Contains(IMetadataMember member)
	{
		return counterparts.ContainsKey(member);
	}

	/// <summary>
	/// Sets the counterpart of a type, or null if it has none.
	/// </summary>
	public void Set(TypeDefinition type, TypeDefinition? counterpart)
	{
		counterparts[type] = counterpart;
	}

	/// <summary>
	/// Sets the counterpart of a field, or null if it has none.
	/// </summary>
	public void Set(FieldDefinition field, FieldDefinition? counterpart)
	{
		counterparts[field] = counterpart;
	}

	/// <summary>
	/// Sets the counterpart of a method, or null if it has none.
	/// </summary>
	public void Set(MethodDefinition method, MethodDefinition? counterpart)
	{
		counterparts[method] = counterpart;
	}

	/// <summary>
	/// Finds out what is known about a member.
	/// </summary>
	/// <param name="member">The member.</param>
	/// <param name="counterpart">The counterpart, or null if there is none or if nothing is known.</param>
	/// <returns>Whether something is known.</returns>
	public bool TryFind<T>(T member, out T? counterpart) where T : class, IMetadataMember
	{
		bool isKnown = counterparts.TryGetValue(member, out IMetadataMember? found);
		counterpart = (T?)found;
		return isKnown;
	}
}
