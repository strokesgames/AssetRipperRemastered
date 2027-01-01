using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes the types in the members of a generic base type with the type arguments that a derived type gives it.
/// </summary>
/// <remarks>
/// The base type can be the one of the editor, while the type arguments come from the game. The decompiler does not allow types that are
/// made of both, so the arguments are put into what is written.
/// </remarks>
internal sealed class TypeWriter
{
	private readonly IReadOnlyList<Argument> arguments;

	private TypeWriter(IReadOnlyList<Argument> arguments)
	{
		this.arguments = arguments;
	}

	/// <summary>
	/// Writes types as they are.
	/// </summary>
	public static TypeWriter Plain { get; } = new([]);

	/// <summary>
	/// Creates the writer for the members of a base type.
	/// </summary>
	/// <param name="baseType">The base type, whose type arguments can have type parameters that this writer replaces.</param>
	public TypeWriter ForMembersOf(IType baseType)
	{
		return new TypeWriter([.. baseType.TypeArguments.Select(argument => new Argument(Write(argument), GetName(argument)))]);
	}

	/// <summary>
	/// Writes a type with its full name.
	/// </summary>
	public AstType Write(IType type)
	{
		TypeSystemAstBuilder builder = CreateBuilder();
		// A type that is nothing but a type parameter has no parent that could get another child.
		TypeReferenceExpression holder = new(builder.ConvertType(type));
		Replace(holder);
		return holder.Type.Detach();
	}

	/// <summary>
	/// Writes the declaration of a member of the base type.
	/// </summary>
	public EntityDeclaration Write(IMember member)
	{
		TypeSystemAstBuilder builder = CreateBuilder();
		builder.ShowAttributes = false;
		builder.UseCustomEvents = true;
		EntityDeclaration declaration = builder.ConvertEntity(member);
		Replace(declaration);
		foreach (AstNode node in declaration.DescendantsAndSelf)
		{
			// Otherwise the declaration would look like the one of the base type.
			node.RemoveAnnotations<ResolveResult>();
		}
		return declaration;
	}

	/// <summary>
	/// Writes a type like the compiler does in its messages.
	/// </summary>
	public string GetName(IType type)
	{
		return CompilerNames.GetType(type, GetArgument);
	}

	/// <summary>
	/// Writes a member like the compiler does in its messages.
	/// </summary>
	public string GetName(IMember member)
	{
		return CompilerNames.Get(member, GetArgument);
	}

	private string? GetArgument(ITypeParameter parameter)
	{
		return Find(parameter)?.Name;
	}

	private void Replace(AstNode root)
	{
		foreach (AstType written in root.Descendants.OfType<AstType>().ToList())
		{
			if (written.GetResolveResult() is TypeResolveResult { Type: ITypeParameter parameter } && Find(parameter) is { } argument)
			{
				written.ReplaceWith(argument.Type.Clone());
			}
		}
		TypeNames.Escape(root);
	}

	private Argument? Find(ITypeParameter parameter)
	{
		return parameter.OwnerType is SymbolKind.TypeDefinition && parameter.Index < arguments.Count ? arguments[parameter.Index] : null;
	}

	private static TypeSystemAstBuilder CreateBuilder()
	{
		TypeSystemAstBuilder builder = new();
		builder.AlwaysUseGlobal = true;
		builder.AddResolveResultAnnotations = true;
		return builder;
	}

	/// <summary>
	/// A type argument in both forms.
	/// </summary>
	private sealed record Argument(AstType Type, string Name);
}
