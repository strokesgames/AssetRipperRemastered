namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL expression.
/// </summary>
internal abstract record class GlslExpression;

/// <summary>
/// A variable reference.
/// </summary>
/// <param name="Name">The identifier.</param>
internal sealed record class GlslIdentifierExpression(string Name) : GlslExpression;

/// <summary>
/// A literal.
/// </summary>
/// <param name="Text">The literal as written.</param>
/// <param name="Type">int, uint, float or bool.</param>
internal sealed record class GlslLiteralExpression(string Text, GlslType Type) : GlslExpression;

/// <summary>
/// A prefix or postfix unary operation.
/// </summary>
/// <param name="Operator">+, -, !, ~, ++ or --.</param>
/// <param name="Operand">The operand.</param>
/// <param name="IsPostfix">Whether the operator follows the operand (only ++ and --).</param>
internal sealed record class GlslUnaryExpression(string Operator, GlslExpression Operand, bool IsPostfix) : GlslExpression;

/// <summary>
/// A binary operation other than assignment.
/// </summary>
internal sealed record class GlslBinaryExpression(string Operator, GlslExpression Left, GlslExpression Right) : GlslExpression;

/// <summary>
/// An assignment, simple or compound.
/// </summary>
/// <param name="Operator">=, +=, -= and so on.</param>
/// <param name="Target">The assigned location.</param>
/// <param name="Value">The value.</param>
internal sealed record class GlslAssignmentExpression(string Operator, GlslExpression Target, GlslExpression Value) : GlslExpression;

/// <summary>
/// The ?: operator.
/// </summary>
internal sealed record class GlslConditionalExpression(GlslExpression Condition, GlslExpression WhenTrue, GlslExpression WhenFalse) : GlslExpression;

/// <summary>
/// A function call or constructor.
/// </summary>
/// <param name="Callee">The function or type name.</param>
/// <param name="Arguments">The arguments.</param>
/// <param name="ArraySize">For an array constructor such as <c>vec4[2](a, b)</c>, the array size expression (or null when it is implicit).</param>
/// <param name="IsArrayConstructor">Whether the call constructs an array.</param>
internal sealed record class GlslCallExpression(string Callee, IReadOnlyList<GlslExpression> Arguments, GlslExpression? ArraySize, bool IsArrayConstructor) : GlslExpression;

/// <summary>
/// An array, vector or matrix subscript.
/// </summary>
internal sealed record class GlslIndexExpression(GlslExpression Target, GlslExpression Index) : GlslExpression;

/// <summary>
/// A swizzle or struct member access.
/// </summary>
internal sealed record class GlslMemberExpression(GlslExpression Target, string Member) : GlslExpression;

/// <summary>
/// The comma operator.
/// </summary>
internal sealed record class GlslSequenceExpression(IReadOnlyList<GlslExpression> Expressions) : GlslExpression;
