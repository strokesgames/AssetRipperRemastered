namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// A declaration at the top level of an MSL program.
/// </summary>
internal abstract record class MslDeclaration;

/// <summary>
/// A struct definition.
/// </summary>
/// <param name="Name">The struct name.</param>
/// <param name="Members">The member declarations.</param>
internal sealed record class MslStructDeclaration(string Name, IReadOnlyList<MslDeclarationStatement> Members) : MslDeclaration;

/// <summary>
/// A function parameter.
/// </summary>
/// <param name="Type">The parameter type.</param>
/// <param name="Declarator">The name, array dimensions and attributes.</param>
internal sealed record class MslParameter(MslTypeReference Type, MslDeclarator Declarator)
{
	/// <summary>
	/// The parameter name.
	/// </summary>
	public string Name => Declarator.Name;
}

/// <summary>
/// A function definition or prototype.
/// </summary>
/// <param name="StageQualifier">The stage qualifier (<c>vertex</c>, <c>fragment</c> or <c>kernel</c>), or an empty string for a helper function.</param>
/// <param name="ReturnType">The return type.</param>
/// <param name="Name">The function name.</param>
/// <param name="Parameters">The parameters.</param>
/// <param name="Body">The body, or null for a prototype.</param>
/// <param name="TemplateParameters">The template type parameter names, empty for a normal function.</param>
internal sealed record class MslFunctionDeclaration(string StageQualifier, MslTypeReference ReturnType, string Name, IReadOnlyList<MslParameter> Parameters, MslBlockStatement? Body, IReadOnlyList<string> TemplateParameters) : MslDeclaration;

/// <summary>
/// A variable at program scope, such as a constant array or a function constant.
/// </summary>
internal sealed record class MslGlobalVariableDeclaration(MslDeclarationStatement Declaration) : MslDeclaration;

/// <summary>
/// A type alias, <c>typedef T name;</c> or <c>using name = T;</c>.
/// </summary>
internal sealed record class MslTypeAliasDeclaration(string Name, MslTypeReference Type) : MslDeclaration;

/// <summary>
/// A parsed MSL program.
/// </summary>
/// <param name="Declarations">The top-level declarations in source order.</param>
internal sealed record class MslProgram(IReadOnlyList<MslDeclaration> Declarations)
{
	/// <summary>
	/// The functions with a stage qualifier.
	/// </summary>
	public IEnumerable<MslFunctionDeclaration> EntryPoints => Declarations.OfType<MslFunctionDeclaration>().Where(f => f.StageQualifier.Length > 0 && f.Body is not null);
}
