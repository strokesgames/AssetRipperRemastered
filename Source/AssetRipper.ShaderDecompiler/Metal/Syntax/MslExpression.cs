namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// An MSL expression.
/// </summary>
internal abstract record class MslExpression;

/// <summary>
/// A variable, function or qualified name such as <c>u_xlat0</c> or <c>access::sample</c>.
/// </summary>
/// <param name="Name">The name. Namespaces other than <c>metal::</c> are kept, separated by <c>::</c>.</param>
internal sealed record class MslIdentifierExpression(string Name) : MslExpression;

/// <summary>
/// A numeric or boolean literal, kept as written.
/// </summary>
/// <param name="Text">The literal text, such as <c>0x1u</c>, <c>1.0</c> or <c>true</c>.</param>
internal sealed record class MslLiteralExpression(string Text) : MslExpression;

/// <summary>
/// A member access, <c>a.b</c> or <c>a-&gt;b</c>, including swizzles.
/// </summary>
/// <param name="Target">The accessed value.</param>
/// <param name="Member">The member name or swizzle.</param>
/// <param name="IsArrow">Whether the access uses <c>-&gt;</c>.</param>
internal sealed record class MslMemberExpression(MslExpression Target, string Member, bool IsArrow) : MslExpression;

/// <summary>
/// An index access, <c>a[i]</c>.
/// </summary>
internal sealed record class MslIndexExpression(MslExpression Target, MslExpression Index) : MslExpression;

/// <summary>
/// A function call, constructor or method call, such as <c>fma(a, b, c)</c>, <c>float4(x)</c> or <c>t.sample(s, uv)</c>.
/// </summary>
/// <param name="Callee">The called expression: an identifier, or a member expression for a method call.</param>
/// <param name="TemplateArguments">Explicit template arguments, as in <c>as_type&lt;uint&gt;(x)</c>.</param>
/// <param name="Arguments">The arguments.</param>
internal sealed record class MslCallExpression(MslExpression Callee, IReadOnlyList<MslTypeReference> TemplateArguments, IReadOnlyList<MslExpression> Arguments) : MslExpression
{
	/// <summary>
	/// The called function name when the callee is an identifier, or null.
	/// </summary>
	public string? FunctionName => (Callee as MslIdentifierExpression)?.Name;
}

/// <summary>
/// A prefix or postfix unary operation, such as <c>-x</c>, <c>!b</c> or <c>i++</c>.
/// </summary>
internal sealed record class MslUnaryExpression(string Operator, MslExpression Operand, bool IsPostfix) : MslExpression;

/// <summary>
/// A binary operation, such as <c>a * b</c> or <c>x &lt;&lt; 2</c>.
/// </summary>
internal sealed record class MslBinaryExpression(string Operator, MslExpression Left, MslExpression Right) : MslExpression;

/// <summary>
/// An assignment, simple or compound, such as <c>a = b</c> or <c>a += b</c>.
/// </summary>
internal sealed record class MslAssignmentExpression(string Operator, MslExpression Target, MslExpression Value) : MslExpression;

/// <summary>
/// A conditional expression, <c>c ? a : b</c>.
/// </summary>
internal sealed record class MslConditionalExpression(MslExpression Condition, MslExpression WhenTrue, MslExpression WhenFalse) : MslExpression;

/// <summary>
/// A C-style cast, <c>(T)x</c>.
/// </summary>
internal sealed record class MslCastExpression(MslTypeReference Type, MslExpression Operand) : MslExpression;

/// <summary>
/// A brace initializer list, <c>{ a, b }</c> or the empty <c>{}</c>.
/// </summary>
internal sealed record class MslInitializerListExpression(IReadOnlyList<MslExpression> Elements) : MslExpression;

/// <summary>
/// A comma expression, as used in the increment of a for loop.
/// </summary>
internal sealed record class MslCommaExpression(IReadOnlyList<MslExpression> Expressions) : MslExpression;
