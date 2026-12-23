using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Writes <c>Activator.CreateInstance&lt;T&gt;()</c> where <c>new T()</c> would not compile (CS0304).
/// </summary>
/// <remarks>
/// The compiler makes a call of that method out of <c>new T()</c>, and the decompiler turns every such call back. Without the constraint
/// <c>new()</c>, the source can only have had the call itself.
/// </remarks>
internal sealed class CreateInstanceTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		foreach (ObjectCreateExpression creation in rootNode.Descendants.OfType<ObjectCreateExpression>().ToList())
		{
			if (creation.Arguments.Count == 0
				&& creation.Initializer is null
				&& creation.Type.GetResolveResult().Type is ITypeParameter { HasDefaultConstructorConstraint: false, HasValueTypeConstraint: false })
			{
				TypeReferenceExpression activator = new(context.TypeSystemAstBuilder.ConvertType(new FullTypeName("System.Activator")));
				MemberReferenceExpression method = new(activator, nameof(Activator.CreateInstance), creation.Type.Detach());
				InvocationExpression call = new(method);
				call.CopyAnnotationsFrom(creation);
				creation.ReplaceWith(call);
			}
		}
	}
}
