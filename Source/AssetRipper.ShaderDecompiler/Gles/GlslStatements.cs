namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A GLSL statement.
/// </summary>
internal abstract record class GlslStatement;

/// <summary>
/// A braced block.
/// </summary>
internal sealed record class GlslBlockStatement(IReadOnlyList<GlslStatement> Statements) : GlslStatement;

/// <summary>
/// A local variable declaration.
/// </summary>
internal sealed record class GlslDeclarationStatement(GlslVariableDeclaration Declaration) : GlslStatement;

/// <summary>
/// An expression evaluated for its side effects.
/// </summary>
internal sealed record class GlslExpressionStatement(GlslExpression Expression) : GlslStatement;

/// <summary>
/// An if statement.
/// </summary>
internal sealed record class GlslIfStatement(GlslExpression Condition, GlslStatement Then, GlslStatement? Else) : GlslStatement;

/// <summary>
/// A for loop.
/// </summary>
/// <param name="Initializer">The init statement (a declaration or expression statement), or null.</param>
/// <param name="Condition">The condition, or null for none.</param>
/// <param name="Step">The step expression, or null.</param>
/// <param name="Body">The body.</param>
internal sealed record class GlslForStatement(GlslStatement? Initializer, GlslExpression? Condition, GlslExpression? Step, GlslStatement Body) : GlslStatement;

/// <summary>
/// A while loop.
/// </summary>
internal sealed record class GlslWhileStatement(GlslExpression Condition, GlslStatement Body) : GlslStatement;

/// <summary>
/// A do-while loop.
/// </summary>
internal sealed record class GlslDoWhileStatement(GlslStatement Body, GlslExpression Condition) : GlslStatement;

/// <summary>
/// A switch statement. Its body holds <see cref="GlslCaseLabelStatement"/>s between the statements.
/// </summary>
internal sealed record class GlslSwitchStatement(GlslExpression Selector, IReadOnlyList<GlslStatement> Body) : GlslStatement;

/// <summary>
/// A case or default label inside a switch body.
/// </summary>
/// <param name="Value">The case value, or null for default.</param>
internal sealed record class GlslCaseLabelStatement(GlslExpression? Value) : GlslStatement;

/// <summary>
/// break, continue, discard or return.
/// </summary>
/// <param name="Keyword">The keyword.</param>
/// <param name="Value">The returned value, or null.</param>
internal sealed record class GlslJumpStatement(string Keyword, GlslExpression? Value) : GlslStatement;

/// <summary>
/// An empty statement or a declaration without effect, such as a local precision statement.
/// </summary>
internal sealed record class GlslEmptyStatement : GlslStatement;
