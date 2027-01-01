using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Finds the way from an error to the code that it is about.
/// </summary>
internal static class RepairNodes
{
	/// <summary>
	/// The nodes around an error, from the inside to the outside.
	/// </summary>
	/// <returns>The nodes, or nothing if another repair has replaced the node since the script was printed.</returns>
	public static IReadOnlyList<AstNode> GetPath(this RepairPlace place)
	{
		List<AstNode> path = [.. place.Node.AncestorsAndSelf];
		return path[^1] == place.Script.Tree ? path : [];
	}

	/// <summary>
	/// Whether a node begins exactly where the compiler reports the error.
	/// </summary>
	public static bool IsStartOf(this RepairPlace place, AstNode node)
	{
		return node.StartLocation == new TextLocation(place.Message.Line, place.Message.Column);
	}

	/// <summary>
	/// The member or type whose code has the node. That can be one accessor of a property.
	/// </summary>
	/// <remarks>
	/// A function inside of a method is declared like a method, but it is a part of the method around it.
	/// </remarks>
	public static EntityDeclaration? GetDeclaration(AstNode node)
	{
		return node.AncestorsAndSelf.OfType<EntityDeclaration>().FirstOrDefault(declaration => declaration.Parent is not LocalFunctionDeclarationStatement);
	}

	/// <summary>
	/// The type around a node, or null.
	/// </summary>
	public static (TypeDeclaration Declaration, ITypeDefinition Definition)? GetType(AstNode node)
	{
		TypeDeclaration? type = node.AncestorsAndSelf.OfType<TypeDeclaration>().FirstOrDefault();
		return type?.GetSymbol() is ITypeDefinition definition ? (type, definition) : null;
	}

	/// <summary>
	/// The name of a type at an error: the node that writes it and the type that it means in the game.
	/// </summary>
	/// <remarks>
	/// The position is that of one identifier, such as <c>Inner</c> in <c>Outer.Inner</c>. If the compiler stumbles over a namespace, the
	/// whole name is found.
	/// </remarks>
	public static (AstNode Name, IType Type)? GetTypeName(IEnumerable<AstNode> path)
	{
		foreach (AstNode node in path.TakeWhile(node => node is Identifier or AstType or IdentifierExpression or TypeReferenceExpression))
		{
			if (node is (AstType or IdentifierExpression) && node.GetResolveResult() is TypeResolveResult { Type: { } type } && type.GetDefinitionOrUnknown() is not null)
			{
				return (node, type);
			}
		}
		return null;
	}

	/// <summary>
	/// The members and types that have at least one of the nodes in their code, for <see cref="RepairChange.Members"/>.
	/// </summary>
	public static IReadOnlyList<IEntity> GetEntities(params IEnumerable<AstNode> nodes)
	{
		return [.. nodes.Select(GetDeclaration).Select(GetEntity).OfType<IEntity>().Distinct()];
	}

	/// <summary>
	/// What a declaration declares, or null for one that a repair has added.
	/// </summary>
	public static IEntity? GetEntity(EntityDeclaration? declaration)
	{
		return declaration?.GetSymbol() as IEntity;
	}

	/// <summary>
	/// The declaration that gets comments for a node: the whole member, not one of its accessors.
	/// </summary>
	public static EntityDeclaration? GetWholeMember(AstNode node)
	{
		EntityDeclaration? declaration = GetDeclaration(node);
		return declaration is Accessor ? declaration.Parent as EntityDeclaration : declaration;
	}

	/// <summary>
	/// Writes a property or indexer that is only <c>=&gt; value</c> with a getter that returns the value.
	/// </summary>
	/// <returns>The getter, or null if the declaration has no such form.</returns>
	public static Accessor? ExpandArrow(EntityDeclaration declaration)
	{
		Expression? value = declaration switch
		{
			PropertyDeclaration property => property.ExpressionBody,
			IndexerDeclaration indexer => indexer.ExpressionBody,
			_ => null,
		};
		if (value is null)
		{
			return null;
		}
		value.Remove();
		Accessor getter = new(AccessorKind.Getter, [], new BlockStatement(new ReturnStatement(value)));
		if ((declaration.GetSymbol() as IProperty)?.Getter is { } method)
		{
			getter.AddAnnotation(new MemberResolveResult(null, method));
		}
		if (declaration is IndexerDeclaration withIndex)
		{
			withIndex.Getter = getter;
		}
		else
		{
			((PropertyDeclaration)declaration).Getter = getter;
		}
		return getter;
	}

	/// <summary>
	/// Replaces an expression by one that contains it, with the brackets that this needs.
	/// </summary>
	/// <returns>The new expression.</returns>
	public static Expression Wrap(Expression expression, Func<Expression, Expression> wrap)
	{
		Expression result = (Expression)expression.ReplaceWith(node => wrap((Expression)node))!;
		AstNode around = result.Parent!;
		InsertParenthesesVisitor brackets = new();
		brackets.InsertParenthesesForReadability = true;
		around.AcceptVisitor(brackets);
		return result;
	}
}
