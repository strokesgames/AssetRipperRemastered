using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Writes a field itself where the decompiler has made a <c>ref</c> variable of it in an iterator, which needs C# 13 (CS8773).
/// </summary>
/// <remarks>
/// The decompiler keeps the place of an assignment in such a variable if it cannot write the value into the same statement. A field of
/// <see langword="this"/> and a static field are the same place wherever they are named, so the variable is not needed. Any other place could
/// be another one later on, and stays as it is.
/// </remarks>
internal sealed class IteratorReferenceTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		foreach (VariableDeclarationStatement declaration in rootNode.Descendants.OfType<VariableDeclarationStatement>().ToList())
		{
			if (declaration is { Type: ComposedType { HasRefSpecifier: true }, Variables.Count: 1 }
				&& declaration.Variables.First() is { Initializer: DirectionExpression { FieldDirection: FieldDirection.Ref, Expression: { } place } } initializer
				&& IsFixed(place)
				&& initializer.GetILVariable() is { } variable
				&& FindBody(declaration) is { } body && IsIterator(body))
			{
				Replace(declaration, body, variable, place);
			}
		}
	}

	private static void Replace(VariableDeclarationStatement declaration, AstNode body, ILVariable variable, Expression place)
	{
		IdentifierExpression[] uses = [.. body.Descendants.OfType<IdentifierExpression>().Where(i => i.GetILVariable() == variable)];
		if (uses.Any(u => u.Parent is AssignmentExpression { Right: DirectionExpression } assignment && assignment.Left == u))
		{
			// It becomes another place.
			return;
		}
		foreach (IdentifierExpression use in uses)
		{
			use.ReplaceWith(place.Clone());
		}
		declaration.Remove();
	}

	/// <summary>
	/// Whether an expression is a field that is the same place in the whole method.
	/// </summary>
	private static bool IsFixed(Expression place)
	{
		return place.GetSymbol() is IField && place is IdentifierExpression or MemberReferenceExpression { Target: ThisReferenceExpression or BaseReferenceExpression or TypeReferenceExpression };
	}

	/// <summary>
	/// The method or the local function that a statement belongs to, or null if it belongs to a lambda expression.
	/// </summary>
	private static AstNode? FindBody(AstNode node)
	{
		return node.Ancestors.FirstOrDefault(a => a is EntityDeclaration or LocalFunctionDeclarationStatement or LambdaExpression or AnonymousMethodExpression) is { } body and not (LambdaExpression or AnonymousMethodExpression) ? body : null;
	}

	private static bool IsIterator(AstNode body)
	{
		return body.Descendants.Any(n => n is YieldReturnStatement or YieldBreakStatement && FindBody(n) == body);
	}
}
