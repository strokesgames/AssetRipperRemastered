using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Says that a type parameter can only be a type without references, with <c>where T : unmanaged</c>.
/// </summary>
/// <remarks>
/// The attribute of the compiler for this constraint gets lost in a player. Code with a pointer to <c>T</c> needs it.
/// </remarks>
internal sealed class ConstraintRepair : IScriptRepair
{
	private const string Unmanaged = "unmanaged";

	public string Name => "Constraint";

	public RepairLevel Level => RepairLevel.Declaration;

	public bool Handles(string code)
	{
		return code is "CS0208" or "CS8377";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		if (CompilerText.GetNames(place.Message.Text) is not [{ } name, ..])
		{
			return null;
		}
		// The message can also name a structure with the type parameter in it.
		IReadOnlySet<string> names = CompilerText.GetIdentifiers(name);
		HashSet<string> seen = new(StringComparer.Ordinal);
		foreach (AstNode owner in place.GetPath())
		{
			(AstNodeCollection<TypeParameterDeclaration>? parameters, AstNodeCollection<Constraint>? constraints) = owner switch
			{
				MethodDeclaration method => (method.TypeParameters, method.Constraints),
				TypeDeclaration type => (type.TypeParameters, type.Constraints),
				DelegateDeclaration @delegate => (@delegate.TypeParameters, @delegate.Constraints),
				_ => ((AstNodeCollection<TypeParameterDeclaration>?)null, (AstNodeCollection<Constraint>?)null),
			};
			if (parameters is null || constraints is null)
			{
				continue;
			}
			// The constraints of an override are those of the method that it overrides.
			bool canHave = owner is not MethodDeclaration declaration || declaration.PrivateImplementationType is null && !declaration.HasModifier(Modifiers.Override);
			List<string> changed = [.. parameters.Select(parameter => parameter.Name).Where(parameter => names.Contains(parameter) && seen.Add(parameter) && canHave && AddConstraint(constraints, parameter))];
			if (changed.Count > 0)
			{
				return new RepairChange(RepairEffect.SameCode, $"{string.Join(" and ", changed)} can only be a type without references, because the code has a pointer to it.", RepairNodes.GetEntities(owner));
			}
		}
		return null;
	}

	private static bool AddConstraint(AstNodeCollection<Constraint> constraints, string parameter)
	{
		Constraint? existing = constraints.FirstOrDefault(constraint => string.Equals(constraint.TypeParameter.Identifier, parameter, StringComparison.Ordinal));
		if (existing is null)
		{
			constraints.Add(new Constraint(new SimpleType(parameter), new PrimitiveType(Unmanaged)));
			return true;
		}
		List<string> kinds = [.. existing.BaseTypes.Select(type => type.ToString())];
		if (kinds.Contains(Unmanaged, StringComparer.Ordinal) || kinds.Contains("class", StringComparer.Ordinal))
		{
			return false;
		}
		// It includes both of these, and C# does not allow them together.
		foreach (AstType type in existing.BaseTypes.Where(type => type.ToString() is "struct" or "new()").ToList())
		{
			type.Remove();
		}
		existing.BaseTypes.InsertBefore(existing.BaseTypes.FirstOrNull(), new PrimitiveType(Unmanaged));
		return true;
	}
}
