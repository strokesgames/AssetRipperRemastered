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
/// <param name="Attributes">The attributes written before or after the stage qualifier, such as <c>[[early_fragment_tests]]</c> or <c>[[patch(triangle, 3)]]</c>.</param>
internal sealed record class MslFunctionDeclaration(string StageQualifier, MslTypeReference ReturnType, string Name, IReadOnlyList<MslParameter> Parameters, MslBlockStatement? Body, IReadOnlyList<string> TemplateParameters, IReadOnlyList<MslAttribute> Attributes) : MslDeclaration
{
	/// <summary>
	/// Finds the attribute named <paramref name="name"/>, or null.
	/// </summary>
	public MslAttribute? GetAttribute(string name)
	{
		return Attributes.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.Ordinal));
	}
}

/// <summary>
/// A template struct, such as SPIRV-Cross's <c>spvUnsafeArray&lt;T, Num&gt;</c>. Only its name is kept: the types it stands for
/// are resolved by name (see <see cref="MslTypeNames"/>), and its member functions are not translated.
/// </summary>
/// <param name="Name">The struct name.</param>
/// <param name="TemplateParameters">The template parameter names.</param>
internal sealed record class MslTemplateStructDeclaration(string Name, IReadOnlyList<string> TemplateParameters) : MslDeclaration;

/// <summary>
/// An explicit template specialization (<c>template&lt;&gt;</c>), such as SPIRV-Cross's <c>bool</c> versions of its subgroup helpers.
/// It is not translated: the general template is written for every argument type instead.
/// </summary>
/// <param name="Function">The specialized function.</param>
internal sealed record class MslTemplateSpecializationDeclaration(MslFunctionDeclaration Function) : MslDeclaration;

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
