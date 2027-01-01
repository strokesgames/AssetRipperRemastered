using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Finds the type that the code around an expression wants, outside of the arguments of a call.
/// </summary>
internal static class ExpectedTypes
{
	/// <summary>
	/// Finds the value around a node that is stored or returned, and the type of the place where it goes.
	/// </summary>
	/// <param name="node">A node in the value.</param>
	/// <returns>The value and the type, or null if the value is only a part of a larger expression.</returns>
	public static (Expression Value, IType Type)? Find(AstNode node)
	{
		foreach (Expression expression in node.AncestorsAndSelf.TakeWhile(n => n is not (Statement or EntityDeclaration)).OfType<Expression>())
		{
			if (GetType(expression) is { } type)
			{
				return type.Kind is TypeKind.Unknown or TypeKind.None or TypeKind.Void ? null : (expression, type);
			}
		}
		return null;
	}

	/// <summary>
	/// The type of the place where a value goes, or null if its parent does not store or return it.
	/// </summary>
	private static IType? GetType(Expression value)
	{
		return value.Parent switch
		{
			AssignmentExpression { Operator: AssignmentOperatorType.Assign } assignment when assignment.Right == value => assignment.Left.GetResolveResult().Type,
			NamedExpression named => named.GetResolveResult().Type,
			VariableInitializer { Parent: VariableDeclarationStatement declaration } => declaration.Type.GetResolveResult().Type,
			VariableInitializer { Parent: FieldDeclaration field } => (field.GetSymbol() as IField)?.Type,
			PropertyDeclaration property => (property.GetSymbol() as IProperty)?.ReturnType,
			IndexerDeclaration indexer => (indexer.GetSymbol() as IProperty)?.ReturnType,
			ArrayInitializerExpression { Parent: ArrayCreateExpression array } => (array.GetResolveResult().Type as ArrayType)?.ElementType,
			ParenthesizedExpression parent => GetType(parent),
			ConditionalExpression parent when parent.Condition != value => GetType(parent),
			ReturnStatement statement => GetReturnType(statement),
			YieldReturnStatement statement => GetYieldType(statement),
			_ => null,
		};
	}

	private static IType? GetReturnType(AstNode statement)
	{
		foreach (AstNode node in statement.Ancestors)
		{
			switch (node)
			{
				case LambdaExpression or AnonymousMethodExpression:
					return (node.GetResolveResult() as LambdaResolveResult)?.ReturnType;
				case Accessor { Parent: EntityDeclaration owner }:
					return (owner.GetSymbol() as IProperty)?.ReturnType;
				case EntityDeclaration declaration:
					return (declaration.GetSymbol() as IMethod)?.ReturnType is { } type && !declaration.HasModifier(Modifiers.Async) ? type : null;
			}
		}
		return null;
	}

	private static IType? GetYieldType(AstNode statement)
	{
		return RepairNodes.GetDeclaration(statement) switch
		{
			Accessor { Parent: EntityDeclaration owner } => GetElementType((owner.GetSymbol() as IProperty)?.ReturnType),
			{ } declaration => GetElementType((declaration.GetSymbol() as IMethod)?.ReturnType),
			null => null,
		};
	}

	private static IType? GetElementType(IType? iterator)
	{
		return iterator is { TypeArguments.Count: 1 } ? iterator.TypeArguments[0] : null;
	}
}
