namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A top-level declaration of a GLSL translation unit.
/// </summary>
internal abstract record class GlslExternalDeclaration;

/// <summary>
/// One entry of a layout qualifier, such as <c>location = 0</c> or <c>row_major</c>.
/// </summary>
/// <param name="Name">The layout identifier.</param>
/// <param name="Value">The value text, or null when the entry has none.</param>
internal sealed record class GlslLayoutQualifier(string Name, string? Value);

/// <summary>
/// The qualifiers of a declaration. Precision qualifiers are dropped while parsing.
/// </summary>
/// <param name="Storage">The storage qualifier: empty, const, uniform, in, out, inout, attribute, varying, buffer or shared.</param>
/// <param name="Interpolation">flat, smooth, noperspective or empty.</param>
/// <param name="IsCentroid">Whether centroid (or sample) interpolation is requested.</param>
/// <param name="Layout">The layout qualifiers.</param>
/// <param name="IsReadOnly">Whether the memory qualifier readonly is present, which marks a storage buffer the stage only reads.</param>
/// <param name="IsCoherent">Whether the memory qualifier coherent is present, the globallycoherent of an HLSL resource.</param>
internal sealed record class GlslQualifiers(string Storage, string Interpolation, bool IsCentroid, IReadOnlyList<GlslLayoutQualifier> Layout, bool IsReadOnly = false, bool IsCoherent = false)
{
	/// <summary>
	/// No qualifiers.
	/// </summary>
	public static GlslQualifiers None { get; } = new(string.Empty, string.Empty, false, []);

	/// <summary>
	/// Whether the layout has the entry <paramref name="name"/>.
	/// </summary>
	public bool HasLayout(string name)
	{
		return Layout.Any(l => string.Equals(l.Name, name, StringComparison.Ordinal));
	}

	/// <summary>
	/// The value of the layout entry <paramref name="name"/>, or null.
	/// </summary>
	public string? GetLayout(string name)
	{
		return Layout.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.Ordinal))?.Value;
	}
}

/// <summary>
/// A type as written in a declaration.
/// </summary>
/// <param name="Name">The type name.</param>
/// <param name="IsArray">Whether the type itself has an array suffix, as in <c>float[4] x</c>.</param>
/// <param name="ArraySize">The array size expression, or null for an unsized array.</param>
internal sealed record class GlslTypeSpecifier(string Name, bool IsArray, GlslExpression? ArraySize);

/// <summary>
/// One declared name of a variable declaration.
/// </summary>
/// <param name="Name">The variable name.</param>
/// <param name="IsArray">Whether the name has an array suffix.</param>
/// <param name="ArraySize">The array size expression, or null for an unsized array.</param>
/// <param name="Initializer">The initializer, or null.</param>
internal sealed record class GlslDeclarator(string Name, bool IsArray, GlslExpression? ArraySize, GlslExpression? Initializer);

/// <summary>
/// A variable declaration, at global scope, in a function, or as a struct or block member.
/// </summary>
internal sealed record class GlslVariableDeclaration(GlslQualifiers Qualifiers, GlslTypeSpecifier Type, IReadOnlyList<GlslDeclarator> Declarators) : GlslExternalDeclaration;

/// <summary>
/// A struct type definition.
/// </summary>
internal sealed record class GlslStructDefinition(string Name, IReadOnlyList<GlslVariableDeclaration> Members) : GlslExternalDeclaration;

/// <summary>
/// An interface block, such as a uniform block.
/// </summary>
/// <param name="Qualifiers">The block qualifiers; the storage is uniform, buffer, in or out.</param>
/// <param name="BlockName">The block name.</param>
/// <param name="Members">The members.</param>
/// <param name="InstanceName">The instance name, or null when the members are global names.</param>
/// <param name="IsInstanceArray">Whether the instance is an array.</param>
internal sealed record class GlslBlockDefinition(GlslQualifiers Qualifiers, string BlockName, IReadOnlyList<GlslVariableDeclaration> Members, string? InstanceName, bool IsInstanceArray) : GlslExternalDeclaration;

/// <summary>
/// A declaration made of qualifiers only, such as <c>layout(num_views = 2) in;</c>.
/// </summary>
internal sealed record class GlslQualifierDeclaration(GlslQualifiers Qualifiers) : GlslExternalDeclaration;

/// <summary>
/// A function parameter.
/// </summary>
/// <param name="Qualifier">in, out, inout or empty.</param>
/// <param name="Type">The type.</param>
/// <param name="Name">The name, or empty for an unnamed parameter.</param>
/// <param name="IsArray">Whether the parameter is an array.</param>
/// <param name="ArraySize">The array size expression.</param>
internal sealed record class GlslParameter(string Qualifier, GlslTypeSpecifier Type, string Name, bool IsArray, GlslExpression? ArraySize);

/// <summary>
/// A function definition, or a prototype when <see cref="Body"/> is null.
/// </summary>
internal sealed record class GlslFunctionDefinition(GlslTypeSpecifier ReturnType, string Name, IReadOnlyList<GlslParameter> Parameters, GlslBlockStatement? Body) : GlslExternalDeclaration;

/// <summary>
/// A parsed GLSL stage.
/// </summary>
internal sealed record class GlslTranslationUnit(IReadOnlyList<GlslExternalDeclaration> Declarations);
