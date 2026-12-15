namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// Compares MSL expressions by structure, for recognizing code shapes that repeat an expression.
/// </summary>
/// <remarks>
/// The expression records hold their operands in lists, which records compare by reference, so their own equality does not
/// tell whether two parsed expressions are written the same way.
/// </remarks>
internal static class MslExpressionEquality
{
	/// <summary>
	/// Whether <paramref name="first"/> and <paramref name="second"/> are the same expression. Expressions of kinds that shapes
	/// never repeat, such as initializer lists, are never equal.
	/// </summary>
	public static bool AreEqual(MslExpression first, MslExpression second)
	{
		return (first, second) switch
		{
			(MslIdentifierExpression a, MslIdentifierExpression b) => string.Equals(a.Name, b.Name, StringComparison.Ordinal),
			(MslLiteralExpression a, MslLiteralExpression b) => string.Equals(a.Text, b.Text, StringComparison.Ordinal),
			(MslMemberExpression a, MslMemberExpression b) => a.IsArrow == b.IsArrow && string.Equals(a.Member, b.Member, StringComparison.Ordinal) && AreEqual(a.Target, b.Target),
			(MslIndexExpression a, MslIndexExpression b) => AreEqual(a.Target, b.Target) && AreEqual(a.Index, b.Index),
			(MslUnaryExpression a, MslUnaryExpression b) => a.IsPostfix == b.IsPostfix && string.Equals(a.Operator, b.Operator, StringComparison.Ordinal) && AreEqual(a.Operand, b.Operand),
			(MslBinaryExpression a, MslBinaryExpression b) => string.Equals(a.Operator, b.Operator, StringComparison.Ordinal) && AreEqual(a.Left, b.Left) && AreEqual(a.Right, b.Right),
			(MslCastExpression a, MslCastExpression b) => string.Equals(a.Type.ToString(), b.Type.ToString(), StringComparison.Ordinal) && AreEqual(a.Operand, b.Operand),
			(MslConditionalExpression a, MslConditionalExpression b) => AreEqual(a.Condition, b.Condition) && AreEqual(a.WhenTrue, b.WhenTrue) && AreEqual(a.WhenFalse, b.WhenFalse),
			(MslCallExpression a, MslCallExpression b) => AreEqual(a.Callee, b.Callee)
				&& a.TemplateArguments.Select(t => t.ToString()).SequenceEqual(b.TemplateArguments.Select(t => t.ToString()), StringComparer.Ordinal)
				&& a.Arguments.Count == b.Arguments.Count
				&& a.Arguments.Zip(b.Arguments).All(p => AreEqual(p.First, p.Second)),
			_ => false,
		};
	}
}
