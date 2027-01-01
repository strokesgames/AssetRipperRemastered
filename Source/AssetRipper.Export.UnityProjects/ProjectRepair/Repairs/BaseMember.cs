using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// A member of a base type or interface, together with the types that a derived type gives it.
/// </summary>
/// <param name="Member">The member as it is declared, from the game or from the editor.</param>
/// <param name="Types">Writes its types.</param>
/// <param name="IsInGame">Whether the base type has the member in the game too. If not, the linker removed it.</param>
internal sealed record BaseMember(IMember Member, TypeWriter Types, bool IsInGame)
{
	/// <summary>
	/// The member as the compiler writes it.
	/// </summary>
	public string Name { get; } = Types.GetName(Member);

	/// <summary>
	/// Whether another member has parameters of the same types.
	/// </summary>
	public bool HasSameParameters(IMember other)
	{
		return HasSameParameters(Member, other);
	}

	/// <summary>
	/// Whether another method has parameters of the same types as a member or an accessor of it.
	/// </summary>
	public bool HasSameParameters(IMember member, IMember other)
	{
		if (member is not IParameterizedMember { Parameters: { } wanted } || other is not IParameterizedMember { Parameters: { } own })
		{
			return member is IEvent && other is IEvent;
		}
		// The names of type parameters of a method can be different, but then their places are the same.
		return wanted.Count == own.Count
			&& (member as IMethod)?.TypeParameters.Count == (other as IMethod)?.TypeParameters.Count
			&& wanted.Zip(own).All(pair => pair.First.ReferenceKind == pair.Second.ReferenceKind && IsSameType(pair.First.Type, pair.Second.Type));
	}

	/// <summary>
	/// Whether a type of the member is the same as one of the derived type.
	/// </summary>
	public bool IsSameType(IType type, IType other)
	{
		return type is ITypeParameter { OwnerType: SymbolKind.Method } parameter && other is ITypeParameter { OwnerType: SymbolKind.Method } own
			? parameter.Index == own.Index
			: string.Equals(Types.Write(type).ToString(), TypeWriter.Plain.Write(other).ToString(), StringComparison.Ordinal);
	}
}
