using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Writes the names of members for people.
/// </summary>
internal static class MemberNames
{
	/// <summary>
	/// The name of a member as in the source, such as <c>Open(int, string)</c> or <c>Speed.get</c>.
	/// </summary>
	public static string Get(EntityDeclaration declaration)
	{
		return declaration switch
		{
			Accessor { Parent: EntityDeclaration owner } accessor => $"{Get(owner)}.{accessor.Kind.ToString().ToLowerInvariant()}",
			MethodDeclaration method => $"{method.Name}({GetParameters(method.Parameters)})",
			ConstructorDeclaration constructor => $"{constructor.Name}({GetParameters(constructor.Parameters)})",
			OperatorDeclaration @operator => $"operator {OperatorDeclaration.GetToken(@operator.OperatorType)}({GetParameters(@operator.Parameters)})",
			IndexerDeclaration indexer => $"this[{GetParameters(indexer.Parameters)}]",
			DestructorDeclaration destructor => $"~{destructor.Name}()",
			FieldDeclaration field => string.Join(", ", field.Variables.Select(variable => variable.Name)),
			EventDeclaration @event => string.Join(", ", @event.Variables.Select(variable => variable.Name)),
			FixedFieldDeclaration field => string.Join(", ", field.Variables.Select(variable => variable.Name)),
			_ => declaration.Name,
		};
	}

	private static string GetParameters(IEnumerable<ParameterDeclaration> parameters)
	{
		return string.Join(", ", parameters.Select(parameter => parameter.Type?.ToString()));
	}
}
