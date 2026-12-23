using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What the constraints of a generic parameter say about the types that can replace it.
/// </summary>
internal static class GenericConstraints
{
	/// <summary>
	/// Finds out whether a parameter only takes reference types or only value types.
	/// </summary>
	/// <remarks>
	/// These are the rules by which IL2CPP decides how it compiles the code for all types, and by which C# decides where null is allowed.
	/// </remarks>
	public static ParameterRestriction GetRestriction(ManagedModel model, GenericParameter parameter)
	{
		if (parameter.HasReferenceTypeConstraint)
		{
			return ParameterRestriction.Reference;
		}
		if (parameter.HasNotNullableValueTypeConstraint)
		{
			return ParameterRestriction.Structure;
		}
		foreach (ITypeDefOrRef constraint in parameter.Constraints.Select(c => c.Constraint).OfType<ITypeDefOrRef>())
		{
			if (!constraint.TryResolve(model.Context, out TypeDefinition? type) || type.IsInterface)
			{
				continue;
			}
			if (type is { Namespace.Value: "System", Name.Value: "Enum" })
			{
				return ParameterRestriction.Structure;
			}
			if (type is not { Namespace.Value: "System", Name.Value: "ValueType" })
			{
				return ParameterRestriction.Reference;
			}
		}
		return ParameterRestriction.None;
	}
}
