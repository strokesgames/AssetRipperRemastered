namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// An MSL statement.
/// </summary>
internal abstract record class MslStatement;

/// <summary>
/// A braced block of statements.
/// </summary>
internal sealed record class MslBlockStatement(IReadOnlyList<MslStatement> Statements) : MslStatement;

/// <summary>
/// One declared name of a declaration, with its array dimensions, attributes and initializer.
/// </summary>
/// <param name="Name">The declared name.</param>
/// <param name="ArrayDimensions">The array dimensions; an entry is null for <c>[]</c>.</param>
/// <param name="Attributes">The attributes after the name.</param>
/// <param name="Initializer">The initializer, or null.</param>
/// <param name="IsConstructorInitializer">Whether the initializer was written as constructor arguments, <c>T x(a, b)</c>; then <see cref="Initializer"/> is a call of the type.</param>
internal sealed record class MslDeclarator(string Name, IReadOnlyList<MslExpression?> ArrayDimensions, IReadOnlyList<MslAttribute> Attributes, MslExpression? Initializer, bool IsConstructorInitializer)
{
	/// <summary>
	/// The attribute named <paramref name="name"/>, or null.
	/// </summary>
	public MslAttribute? GetAttribute(string name)
	{
		return Attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.Ordinal));
	}
}

/// <summary>
/// A variable declaration with one or more declarators.
/// </summary>
/// <param name="Type">The declared type.</param>
/// <param name="Declarators">The declared names.</param>
/// <param name="Qualifiers">Storage qualifiers such as <c>constexpr</c> or <c>static</c>.</param>
internal sealed record class MslDeclarationStatement(MslTypeReference Type, IReadOnlyList<MslDeclarator> Declarators, IReadOnlyList<string> Qualifiers) : MslStatement;

/// <summary>
/// An expression used as a statement.
/// </summary>
internal sealed record class MslExpressionStatement(MslExpression Expression) : MslStatement;

/// <summary>
/// An if statement.
/// </summary>
internal sealed record class MslIfStatement(MslExpression Condition, MslStatement Then, MslStatement? Else) : MslStatement;

/// <summary>
/// A for loop. Each part may be missing.
/// </summary>
internal sealed record class MslForStatement(MslStatement? Initializer, MslExpression? Condition, MslExpression? Increment, MslStatement Body) : MslStatement;

/// <summary>
/// A while loop.
/// </summary>
internal sealed record class MslWhileStatement(MslExpression Condition, MslStatement Body) : MslStatement;

/// <summary>
/// A do-while loop.
/// </summary>
internal sealed record class MslDoWhileStatement(MslStatement Body, MslExpression Condition) : MslStatement;

/// <summary>
/// One section of a switch statement.
/// </summary>
/// <param name="Labels">The case values; a null entry is the <c>default</c> label.</param>
/// <param name="Statements">The statements of the section.</param>
internal sealed record class MslSwitchSection(IReadOnlyList<MslExpression?> Labels, IReadOnlyList<MslStatement> Statements);

/// <summary>
/// A switch statement.
/// </summary>
internal sealed record class MslSwitchStatement(MslExpression Value, IReadOnlyList<MslSwitchSection> Sections) : MslStatement;

/// <summary>
/// A break, continue or empty statement.
/// </summary>
/// <param name="Keyword">The keyword: <c>break</c>, <c>continue</c> or an empty string for <c>;</c>.</param>
internal sealed record class MslJumpStatement(string Keyword) : MslStatement;

/// <summary>
/// A return statement.
/// </summary>
internal sealed record class MslReturnStatement(MslExpression? Value) : MslStatement;
