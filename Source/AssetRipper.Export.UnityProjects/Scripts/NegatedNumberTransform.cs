using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.IL;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Writes <c>-x</c> where the decompiler writes <c>0f - x</c> for the instruction that changes the sign of a floating-point number.
/// </summary>
/// <remarks>
/// The two are not the same: for zero, the first gives negative zero and the second gives zero. A subtraction that was one in the IL
/// stays as it is. There, the zero comes from an instruction of its own, while the decompiler makes one up for a negation.
/// </remarks>
internal sealed class NegatedNumberTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context) => Run(rootNode);

	/// <returns>Whether there was such a number.</returns>
	public static bool Run(AstNode rootNode)
	{
		bool found = false;
		foreach (BinaryOperatorExpression subtraction in rootNode.Descendants.OfType<BinaryOperatorExpression>().ToList())
		{
			if (subtraction.Operator is BinaryOperatorType.Subtract && subtraction.Annotations.OfType<BinaryNumericInstruction>().Any(IsNegation))
			{
				UnaryOperatorExpression negation = new(UnaryOperatorType.Minus, subtraction.Right.Detach());
				negation.CopyAnnotationsFrom(subtraction);
				subtraction.ReplaceWith(negation);
				found = true;
			}
		}
		return found;
	}

	private static bool IsNegation(BinaryNumericInstruction instruction)
	{
		return instruction.Operator is BinaryNumericOperator.Sub && instruction.Left switch
		{
			LdcF4 { Value: 0 } zero => zero.ILRangeIsEmpty && float.IsPositive(zero.Value),
			LdcF8 { Value: 0 } zero => zero.ILRangeIsEmpty && double.IsPositive(zero.Value),
			_ => false,
		};
	}
}
