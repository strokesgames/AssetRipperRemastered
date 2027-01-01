using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Gives the elements of a tuple the same names in a member and in the interface or base type that it belongs to.
/// </summary>
/// <remarks>
/// The names only exist for the compiler. A player keeps those of members, but not those in the list of interfaces, so the export writes
/// <c>class Bits : IEnumerator&lt;(int, bool)&gt;</c> with a property <c>(int bit, bool set) Current</c>, which C# does not accept.
/// </remarks>
internal sealed class TupleNameRepair : IScriptRepair
{
	public string Name => "TupleName";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return code is "CS8139" or "CS8141";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (path.Count == 0 || RepairNodes.GetWholeMember(path[0]) is not { Parent: TypeDeclaration type } member || member is TypeDeclaration)
		{
			return null;
		}
		TupleAstType[] named = [.. GetSignature(member).SelectMany(written => written.DescendantsAndSelf).OfType<TupleAstType>().Where(tuple => tuple.Elements.Any(HasName))];
		// The code that uses the member needs its names, so the list of base types gets them.
		bool isTypeArgument = false;
		bool changed = false;
		foreach (TupleAstType tuple in type.BaseTypes.SelectMany(baseType => baseType.DescendantsAndSelf).OfType<TupleAstType>().ToList())
		{
			if (named.FirstOrDefault(other => GetTypes(other).SequenceEqual(GetTypes(tuple), StringComparer.Ordinal)) is not { } source)
			{
				continue;
			}
			isTypeArgument = true;
			if (!tuple.Elements.Any(HasName))
			{
				CopyNames(source, tuple);
				changed = true;
			}
		}
		if (isTypeArgument)
		{
			return changed ? new RepairChange(RepairEffect.SameCode, $"The tuples in the base types of {type.Name} have the names that {member.Name} uses.", RepairNodes.GetEntities(member)) : null;
		}
		return TakeNamesOfBaseMember(member) ? new RepairChange(RepairEffect.SameCode, $"The tuples of {member.Name} have the names that the base type uses.", RepairNodes.GetEntities(member)) : null;
	}

	/// <summary>
	/// The base type has other names and is no type argument, so the member has to take them.
	/// </summary>
	private static bool TakeNamesOfBaseMember(EntityDeclaration member)
	{
		if (RepairNodes.GetEntity(member) is not IMember own || InheritanceHelper.GetBaseMembers(own, true).FirstOrDefault() is not { } wanted)
		{
			return false;
		}
		IEnumerable<IType> types = [wanted.ReturnType, .. (wanted as IParameterizedMember)?.Parameters.Select(parameter => parameter.Type.UnwrapByRef()) ?? []];
		bool changed = false;
		foreach ((AstType written, IType type) in GetSignature(member).Zip(types).ToList())
		{
			AstType right = TypeNames.Create(type);
			if (written.DescendantsAndSelf.OfType<TupleAstType>().Any() && TypeNames.CanName(type) && !string.Equals(written.ToString(), right.ToString(), StringComparison.Ordinal))
			{
				written.ReplaceWith(right);
				changed = true;
			}
		}
		return changed;
	}

	private static List<AstType> GetSignature(EntityDeclaration member)
	{
		return [member.ReturnType, .. member.Children.OfType<ParameterDeclaration>().Select(parameter => parameter.Type).OfType<AstType>()];
	}

	private static bool HasName(TupleTypeElement element)
	{
		return !string.IsNullOrEmpty(element.Name);
	}

	private static IEnumerable<string> GetTypes(TupleAstType tuple)
	{
		return tuple.Elements.Select(element => element.Type.ToString());
	}

	private static void CopyNames(TupleAstType source, TupleAstType target)
	{
		foreach ((TupleTypeElement from, TupleTypeElement to) in source.Elements.Zip(target.Elements).Where(pair => HasName(pair.First)))
		{
			to.Name = from.Name;
		}
	}
}
