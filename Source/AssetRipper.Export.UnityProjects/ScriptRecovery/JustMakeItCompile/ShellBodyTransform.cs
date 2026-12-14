using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;

/// <summary>
/// Makes stub bodies of shelled methods safe to call, in the decompiled source.
/// </summary>
/// <remarks>
/// A stub returns null. That is fine for most methods, but an iterator should yield nothing and a task should be complete:
/// <list type="bullet">
/// <item><c>IEnumerator</c> and <c>IEnumerable</c> methods get <c>yield break;</c>, so coroutines such as <c>IEnumerator Start()</c> do nothing.</item>
/// <item><c>Task</c> methods return <c>Task.CompletedTask</c>, and <c>Task&lt;T&gt;</c> methods <c>Task.FromResult(default(T))</c>.</item>
/// </list>
/// Only methods whose whole body is <c>return null;</c> are changed, and a method only becomes an iterator when it can be one.
/// </remarks>
internal sealed class ShellBodyTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		// Fully qualified names, so the new code compiles whether or not the file has using declarations.
		TypeSystemAstBuilder types = new() { AlwaysUseGlobal = true };
		foreach (MethodDeclaration method in rootNode.DescendantsAndSelf.OfType<MethodDeclaration>().ToList())
		{
			if (method.Body is not { } body || body.Statements.Count != 1)
			{
				continue;
			}
			if (body.Statements.First() is not ReturnStatement { Expression: NullReferenceExpression } returnStatement)
			{
				continue;
			}
			if (method.GetSymbol() is not IMethod symbol)
			{
				continue;
			}
			IType returnType = symbol.ReturnType;
			// Iterators cannot have ref, in or out parameters, pointers or ref structs.
			bool canBeIterator = !symbol.Parameters.Any(p => p.ReferenceKind != ReferenceKind.None
				|| p.Type.Kind is TypeKind.Pointer or TypeKind.FunctionPointer || p.Type.IsByRefLike);
			if (canBeIterator && (returnType.IsKnownType(KnownTypeCode.IEnumerator)
				|| returnType.IsKnownType(KnownTypeCode.IEnumerable)
				|| returnType.IsKnownType(KnownTypeCode.IEnumeratorOfT)
				|| returnType.IsKnownType(KnownTypeCode.IEnumerableOfT)))
			{
				returnStatement.ReplaceWith(new YieldBreakStatement());
			}
			else if (returnType.IsKnownType(KnownTypeCode.Task))
			{
				returnStatement.Expression.ReplaceWith(
					new MemberReferenceExpression(new TypeReferenceExpression(types.ConvertType(returnType)), "CompletedTask"));
			}
			else if (returnType.IsKnownType(KnownTypeCode.TaskOfT) && returnType.TypeArguments.Count == 1)
			{
				IType task = context.TypeSystem.FindType(KnownTypeCode.Task);
				IType result = returnType.TypeArguments[0];
				MemberReferenceExpression fromResult = new(new TypeReferenceExpression(types.ConvertType(task)), "FromResult", types.ConvertType(result));
				returnStatement.Expression.ReplaceWith(new InvocationExpression(fromResult, new DefaultValueExpression(types.ConvertType(result))));
			}
		}
	}
}
