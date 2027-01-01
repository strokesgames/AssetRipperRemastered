using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Finds the source of the methods of the game.
/// </summary>
/// <param name="compiler">Knows the project.</param>
/// <param name="sources">Opens the scripts.</param>
/// <param name="libraries">The assemblies of the game.</param>
internal sealed class MethodSources(IScriptCompiler compiler, ScriptSources sources, GameLibraries libraries)
{
	/// <summary>
	/// Adds the methods that the compiler made for some methods.
	/// </summary>
	public IReadOnlySet<int> AddGenerated(string assembly, IEnumerable<int> methods)
	{
		return libraries.Find(assembly) is { } library ? GeneratedMethods.AddTo(library, methods) : new HashSet<int>(methods);
	}

	/// <summary>
	/// Finds the script with a method.
	/// </summary>
	public string? FindFile(MethodKey method)
	{
		if (sources.Opened.FirstOrDefault(file => file.Methods.Contains(method.Token) && ScriptFileTypes.GetPathInAssembly(method.Assembly, file.Path) is not null) is { } opened)
		{
			return opened.Path;
		}
		if (libraries.Find(method.Assembly) is not { } library || GetTypeName(library, method.Token) is not { } name)
		{
			return null;
		}
		return compiler.Project.Assemblies
			.Where(assembly => assembly.Name == method.Assembly)
			.SelectMany(assembly => assembly.Sources)
			.Where(path => string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.OrdinalIgnoreCase))
			.FirstOrDefault(path => sources.Open(method.Assembly, path).Methods.Contains(method.Token));
	}

	/// <summary>
	/// The name of the outermost type around a method, without the number of its type parameters.
	/// </summary>
	private static string? GetTypeName(MetadataFile library, int token)
	{
		if (MetadataTokens.EntityHandle(token) is not { Kind: HandleKind.MethodDefinition } handle)
		{
			return null;
		}
		MetadataReader metadata = library.Metadata;
		TypeDefinitionHandle type = metadata.GetMethodDefinition((MethodDefinitionHandle)handle).GetDeclaringType();
		while (metadata.GetTypeDefinition(type).GetDeclaringType() is { IsNil: false } parent)
		{
			type = parent;
		}
		return metadata.GetString(metadata.GetTypeDefinition(type).Name).Split('`')[0];
	}

	/// <summary>
	/// The method in the source that a method of the compiler was made for, or the method itself.
	/// </summary>
	public int FindOwner(MethodKey method, string path)
	{
		foreach ((_, int token) in GetDeclarations(method.Assembly, path))
		{
			if (token == method.Token || AddGenerated(method.Assembly, [token]).Contains(method.Token))
			{
				return token;
			}
		}
		return method.Token;
	}

	/// <summary>
	/// All names in the source of a method, and its own name.
	/// </summary>
	public HashSet<string> FindNames(MethodKey method, string path)
	{
		return [.. FindSource(method, path).Select(GetName).OfType<string>()];
	}

	/// <summary>
	/// Whether an alias can give another meaning to the source of a method. It cannot if the name meant the same type there already.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="path">The script with the method. It has the alias.</param>
	/// <param name="names">The names of the aliases.</param>
	public bool DependsOnAlias(MethodKey method, string path, IReadOnlySet<string> names)
	{
		if (sources.Open(method.Assembly, path).Script?.Tree is not { } tree)
		{
			return true;
		}
		Dictionary<string, string> targets = new(StringComparer.Ordinal);
		foreach (UsingAliasDeclaration alias in tree.Children.OfType<UsingAliasDeclaration>())
		{
			targets[alias.Alias] = alias.Import.ToString();
		}
		// Behind a dot, an alias has no meaning.
		return FindSource(method, path).Any(node => node switch
		{
			SimpleType { Identifier: { } name } type => names.Contains(name) && !(type.GetResolveResult().Type.GetDefinition() is { } definition && definition.FullName == targets.GetValueOrDefault(name)),
			IdentifierExpression identifier => names.Contains(identifier.Identifier),
			_ => false,
		});
	}

	/// <summary>
	/// Whether a comparison in the source of a method can call an operator that a repair has added.
	/// </summary>
	/// <remarks>
	/// The source does not name the operators that it calls. Nearly every method compares something, so only a comparison with a type of the
	/// script that got the operator counts.
	/// </remarks>
	/// <param name="method">The method.</param>
	/// <param name="path">The script with the method.</param>
	/// <param name="change">The repair.</param>
	public bool CanCallOperator(MethodKey method, string path, ScriptChange change)
	{
		List<BinaryOperatorExpression> comparisons = [.. FindSource(method, path).OfType<BinaryOperatorExpression>().Where(comparison => GetOperatorName(comparison.Operator) is { } name && change.Names.Contains(name))];
		if (comparisons.Count == 0 || sources.Open(change.Assembly, change.Target).Script?.Tree is not { } tree)
		{
			return false;
		}
		HashSet<string> types = [.. tree.Descendants.OfType<TypeDeclaration>().Select(declaration => declaration.GetSymbol()).OfType<ITypeDefinition>().Select(type => type.ReflectionName)];
		return comparisons.Any(comparison => IsAnyOf(comparison.Left, types) || IsAnyOf(comparison.Right, types));
	}

	/// <summary>
	/// Whether an operand has one of some types, or a type that comes from one of them.
	/// </summary>
	private static bool IsAnyOf(Expression? operand, HashSet<string> types)
	{
		return operand is not null && operand.GetResolveResult().Type.GetNonInterfaceBaseTypes().Any(type => type.GetDefinition() is { } definition && types.Contains(definition.ReflectionName));
	}

	/// <summary>
	/// All nodes of the declaration of a method, or of the whole script if the method has none.
	/// </summary>
	private IEnumerable<AstNode> FindSource(MethodKey method, string path)
	{
		int owner = FindOwner(method, path);
		AstNode? node = GetDeclarations(method.Assembly, path).FirstOrDefault(declaration => declaration.Token == owner).Declaration ?? (AstNode?)sources.Open(method.Assembly, path).Script?.Tree;
		return node?.DescendantsAndSelf ?? [];
	}

	private static string? GetOperatorName(BinaryOperatorType type)
	{
		return type switch
		{
			BinaryOperatorType.Equality => "op_Equality",
			BinaryOperatorType.InEquality => "op_Inequality",
			BinaryOperatorType.LessThan => "op_LessThan",
			BinaryOperatorType.LessThanOrEqual => "op_LessThanOrEqual",
			BinaryOperatorType.GreaterThan => "op_GreaterThan",
			BinaryOperatorType.GreaterThanOrEqual => "op_GreaterThanOrEqual",
			_ => null,
		};
	}

	private static string? GetName(AstNode node)
	{
		return node switch
		{
			SimpleType type => type.Identifier,
			MemberType type => type.MemberName,
			IdentifierExpression identifier => identifier.Identifier,
			MemberReferenceExpression reference => reference.MemberName,
			EntityDeclaration declaration => declaration.Name,
			_ => null,
		};
	}

	private IEnumerable<(EntityDeclaration Declaration, int Token)> GetDeclarations(string assembly, string path)
	{
		return (sources.Open(assembly, path).Script?.Tree.Descendants ?? [])
			.OfType<EntityDeclaration>()
			.SelectMany(declaration => declaration.GetSymbol() is IEntity symbol ? MemberTokens.GetMethods(symbol, assembly).Select(token => (declaration, token)) : []);
	}
}
