using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Resolver;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Writes both casts where the code calls two conversion operators one after the other, as in <c>(UserId)(Utf8String)text</c>.
/// </summary>
/// <remarks>
/// The decompiler leaves the inner cast out if its operator is implicit. That is right for an argument of a method, but a cast never
/// uses more than one operator, so <c>(UserId)text</c> does not compile (CS0030).
/// </remarks>
internal sealed class OperatorArgumentTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		foreach (CastExpression cast in rootNode.Descendants.OfType<CastExpression>().ToList())
		{
			if (GetOperator(cast) is { Parameters: [{ Type: { } expected }] }
				&& GetWrittenType(cast.Expression) is { } written
				&& NeedsOperator(written, expected, context))
			{
				Expression argument = cast.Expression.Detach();
				cast.Expression = new CastExpression(context.TypeSystemAstBuilder.ConvertType(expected), argument);
			}
		}
	}

	/// <summary>
	/// The operator that a cast calls. The decompiler still has it as the call that it was in the IL.
	/// </summary>
	private static IMethod? GetOperator(CastExpression cast)
	{
		return cast.GetResolveResult() switch
		{
			ConversionResolveResult { Conversion: { IsUserDefined: true, Method: { } method } } => method,
			MemberResolveResult { Member: IMethod { IsOperator: true } method } => method,
			_ => null,
		};
	}

	/// <summary>
	/// The type that the compiler sees. An operator that is not written is only a note on the expression.
	/// </summary>
	private static IType? GetWrittenType(Expression expression)
	{
		ResolveResult result = expression.GetResolveResult();
		if (expression is not CastExpression && result is ConversionResolveResult { Conversion.IsUserDefined: true } conversion)
		{
			result = conversion.Input;
		}
		return result.IsError ? null : result.Type;
	}

	private static bool NeedsOperator(IType written, IType expected, TransformContext context)
	{
		return CSharpConversions.Get(context.TypeSystem).ImplicitConversion(written, expected).IsUserDefined;
	}
}
