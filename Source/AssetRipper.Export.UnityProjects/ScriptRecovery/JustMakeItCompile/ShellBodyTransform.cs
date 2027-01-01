using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;

/// <summary>
/// Makes stub bodies of shelled methods safe to call, in the decompiled source.
/// </summary>
/// <remarks>
/// A stub returns null. That is fine for most methods, but not for iterators and tasks, see <see cref="StubBody"/>.
/// Only methods whose whole body is <c>return null;</c> are changed, and a method only becomes an iterator when it can be one.
/// </remarks>
internal sealed class ShellBodyTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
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
			if (method.GetSymbol() is IMethod symbol && StubBody.TryCreateSafeReturn(symbol) is { } safeReturn)
			{
				returnStatement.ReplaceWith(safeReturn);
			}
		}
	}
}
