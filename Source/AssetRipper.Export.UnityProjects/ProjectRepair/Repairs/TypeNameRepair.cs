using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Says which type a name means, with <c>using X = N.X;</c> or with the full name <c>global::N.X</c>.
/// </summary>
/// <remarks>
/// The libraries of the editor have types that the linker removed from the game, so a name can mean two types in the project. The
/// decompiler could not know that, but it knows which type the game uses. One change is enough for all places in a file.
/// If the other type has no namespace, or is in a namespace around the script, C# takes it without a word, and only the use of the wrong type
/// is an error. Then every place in the file that means the type of the game gets the full name, also those without an error.
/// </remarks>
internal sealed class TypeNameRepair : IScriptRepair
{
	public string Name => "TypeName";

	public RepairLevel Level => RepairLevel.Spelling;

	public bool Handles(string code)
	{
		return code is "CS0103" or "CS0104" or "CS0118" or "CS0234" or "CS0246" or "CS0400" or "CS0426" || IsAboutTypes(code);
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		IReadOnlyList<AstNode> path = place.GetPath();
		if (IsAboutTypes(place.Message.Code))
		{
			return path.Count == 0 ? null : AvoidGlobalType(place) ?? AvoidNearerType(place, path[0]);
		}
		if (path.OfType<UsingDeclaration>().FirstOrDefault() is { } import)
		{
			return RemoveImport(place, import);
		}
		if (RepairNodes.GetTypeName(path) is not { } name || name.Type.GetDefinition() is not { } definition || !TypeNames.CanName(name.Type) || !CanSee(place, definition))
		{
			return null;
		}
		if (place.Message.Code is "CS0104" && HasAlias(place.Script.Tree, name.Type))
		{
			// The same error at another place has added it a moment ago.
			return null;
		}
		IReadOnlyList<AstNode> places = FindPlaces(place.Script.Tree, name.Name, name.Type);
		if (place.Message.Code is "CS0104" && CanHaveAlias(place.Script.Tree, name.Name, name.Type) && AddAlias(place.Script.Tree, name.Type))
		{
			return new RepairChange(RepairEffect.SameCode, $"{name.Type.Name} means {name.Type.FullName} in this file.", RepairNodes.GetEntities(places));
		}
		if (place.Message.Code is "CS0426" && WriteOuterType(place.Script.Tree, name.Type) is { } outer)
		{
			return outer;
		}
		return WriteFullNames(places, name.Type);
	}

	/// <summary>
	/// If the compiler does not find a nested type, it has found the wrong type around it. So that one gets its full name, everywhere in the file:
	/// the other uses of the wrong type are not even errors before this one is right.
	/// </summary>
	private static RepairChange? WriteOuterType(SyntaxTree tree, IType nested)
	{
		IType? outer = nested.DeclaringType;
		while (outer?.DeclaringType is { } next)
		{
			outer = next;
		}
		return outer?.GetDefinition() is not { } definition ? null
			: WriteFullNames([.. tree.Descendants.Where(node => string.Equals(GetShortName(node), TypeNames.Escape(definition.Name), StringComparison.Ordinal) && IsType(node, definition))], definition);
	}

	/// <summary>
	/// The errors that come from the use of a wrong type: another one is wanted, this one does not have a member, or this one is static and has
	/// no objects, like the <c>Random</c> of the engine in place of the one of the class library.
	/// </summary>
	private static bool IsAboutTypes(string code)
	{
		return code is "CS0019" or "CS0029" or "CS0117" or "CS0266" or "CS0311" or "CS1061" or "CS1503" or "CS1729" or "CS0712" or "CS0716" or "CS0719" or "CS0721" or "CS0722" or "CS0723";
	}

	/// <summary>
	/// C# looks for a name in the namespaces around the code before it looks at the lines with <c>using</c>. If the editor has a type there that
	/// the linker removed from the game, it hides the one that the game uses. The message only has the short names of the types.
	/// </summary>
	private static RepairChange? AvoidNearerType(RepairPlace place, AstNode around)
	{
		if (around.AncestorsAndSelf.OfType<NamespaceDeclaration>().FirstOrDefault()?.FullName is not { Length: > 0 } ownNamespace)
		{
			return null;
		}
		HashSet<string> names = [.. CompilerText.GetNames(place.Message.Text).SelectMany(CompilerText.GetIdentifiers)];
		foreach (AstNode node in place.Script.Tree.Descendants.Where(node => GetShortName(node) is { } name && names.Contains(name)))
		{
			if (node.GetResolveResult() is TypeResolveResult { Type: { DeclaringType: null } type } && type.GetDefinition() is { } definition
				&& IsHidden(ownNamespace, definition, place.Context)
				&& WriteFullNames(FindPlaces(place.Script.Tree, node, type), type) is { } change)
			{
				return change;
			}
		}
		return null;
	}

	/// <summary>
	/// Whether the editor has another type with the same name in one of the namespaces around the code, and the type itself is in none that is nearer.
	/// </summary>
	private static bool IsHidden(string ownNamespace, ITypeDefinition type, IRepairContext context)
	{
		for (string near = ownNamespace; near.Length > 0; near = near[..Math.Max(near.LastIndexOf('.'), 0)])
		{
			if (string.Equals(near, type.Namespace, StringComparison.Ordinal))
			{
				return false;
			}
			if (context.FindEditorType(new TopLevelTypeName(near, type.Name, type.TypeParameterCount)) is not null)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// If the message has a type without a namespace, and the script uses this name for a type in a namespace, then the compiler has found
	/// another type than the one of the game.
	/// </summary>
	private static RepairChange? AvoidGlobalType(RepairPlace place)
	{
		foreach (string name in CompilerText.GetNames(place.Message.Text))
		{
			AstNode? wrong = place.Script.Tree.Descendants.FirstOrDefault(node => string.Equals(GetShortName(node), name, StringComparison.Ordinal)
				&& node.GetResolveResult() is TypeResolveResult { Type: { DeclaringType: null } type } && type.GetDefinition() is { Namespace.Length: > 0 });
			if (wrong is not null && !HasAlias(place.Script.Tree, wrong.GetResolveResult().Type))
			{
				IType type = wrong.GetResolveResult().Type;
				return WriteFullNames(FindPlaces(place.Script.Tree, wrong, type), type);
			}
		}
		return null;
	}

	private static RepairChange? WriteFullNames(IReadOnlyList<AstNode> places, IType type)
	{
		IReadOnlyList<IEntity> entities = RepairNodes.GetEntities(places);
		int count = places.Count(WriteFullName);
		return count == 0 ? null : new RepairChange(RepairEffect.SameCode, $"{type.FullName} is written with its full name.", entities);
	}

	/// <summary>
	/// Whether the script can see the type at all. Another version of the editor may lack a type that the game uses, and an assembly with a
	/// definition cannot use one without, although the recovered code may name it.
	/// </summary>
	private static bool CanSee(RepairPlace place, ITypeDefinition type)
	{
		if (type.ParentModule?.AssemblyName is not { } assembly)
		{
			return false;
		}
		ScriptProject project = place.Context.Project;
		if (string.Equals(assembly, place.Script.Assembly, StringComparison.Ordinal))
		{
			return true;
		}
		if (project.Assemblies.FirstOrDefault(other => string.Equals(other.Name, assembly, StringComparison.Ordinal)) is { } target)
		{
			return project.Assemblies.FirstOrDefault(own => string.Equals(own.Name, place.Script.Assembly, StringComparison.Ordinal)) is { } own
				&& (own.DefinitionFile is null || target.DefinitionFile is not null && own.References.Contains(assembly, StringComparer.Ordinal));
		}
		return project.Packages.Contains(assembly, StringComparer.Ordinal)
			|| project.Libraries.Any(path => string.Equals(Path.GetFileNameWithoutExtension(path), assembly, StringComparison.OrdinalIgnoreCase))
			|| place.Context.FindEditorType(type.FullTypeName) is not null;
	}

	/// <summary>
	/// Nothing can come from a namespace that the compiler does not have.
	/// </summary>
	private static RepairChange RemoveImport(RepairPlace place, UsingDeclaration import)
	{
		string @namespace = import.Namespace;
		foreach (UsingDeclaration same in place.Script.Tree.Descendants.OfType<UsingDeclaration>().Where(u => string.Equals(u.Namespace, @namespace, StringComparison.Ordinal)).ToList())
		{
			same.Remove();
		}
		return new RepairChange(RepairEffect.SameCode, $"The line using {@namespace}; is gone, because the project does not have this namespace.", []);
	}

	/// <summary>
	/// All places that write the type in the same way.
	/// </summary>
	private static List<AstNode> FindPlaces(SyntaxTree tree, AstNode name, IType type)
	{
		if (GetShortName(name) is not { } shortName)
		{
			string text = name.ToString();
			return [.. tree.Descendants.Where(node => node.GetType() == name.GetType() && IsType(node, type) && string.Equals(node.ToString(), text, StringComparison.Ordinal))];
		}
		return [.. tree.Descendants.Where(node => string.Equals(GetShortName(node), shortName, StringComparison.Ordinal) && IsType(node, type))];
	}

	private static bool IsType(AstNode node, IType type)
	{
		return node.GetResolveResult() is TypeResolveResult { Type: { } other } && Equals(other.GetDefinition(), type.GetDefinition());
	}

	/// <summary>
	/// The name if it is only one word, and not a part of a longer name.
	/// </summary>
	private static string? GetShortName(AstNode node)
	{
		return node switch
		{
			SimpleType simple => simple.Identifier,
			IdentifierExpression expression => expression.Identifier,
			_ => null,
		};
	}

	/// <summary>
	/// Whether an alias can take the place of the name everywhere in the file.
	/// </summary>
	/// <remarks>
	/// An alias cannot leave type arguments open, and it would also change other types with the name. The name of an attribute can lack its
	/// ending.
	/// </remarks>
	private static bool CanHaveAlias(SyntaxTree tree, AstNode name, IType type)
	{
		return type is { DeclaringType: null, TypeParameterCount: 0 }
			&& string.Equals(GetShortName(name), TypeNames.Escape(type.Name), StringComparison.Ordinal)
			&& !tree.Descendants.Any(node => string.Equals(GetShortName(node), GetShortName(name), StringComparison.Ordinal) && node.GetResolveResult() is TypeResolveResult && !IsType(node, type));
	}

	private static bool HasAlias(SyntaxTree tree, IType type)
	{
		return tree.Children.OfType<UsingAliasDeclaration>().Any(alias => string.Equals(alias.Alias, TypeNames.Escape(type.Name), StringComparison.Ordinal));
	}

	private static bool AddAlias(SyntaxTree tree, IType type)
	{
		if (tree.Children.LastOrDefault(node => node is UsingDeclaration or UsingAliasDeclaration) is not { } last)
		{
			return false;
		}
		tree.Members.InsertAfter(last, new UsingAliasDeclaration(TypeNames.Escape(type.Name), TypeNames.CreateForAlias(type)));
		return true;
	}

	private static bool WriteFullName(AstNode node)
	{
		IType type = node.GetResolveResult().Type;
		if (node.Parent is null || !TypeNames.CanName(type))
		{
			return false;
		}
		AstType full = TypeNames.Create(type);
		if (string.Equals(full.ToString(), node.ToString(), StringComparison.Ordinal))
		{
			return false;
		}
		node.ReplaceWith(node is IdentifierExpression ? new TypeReferenceExpression(full) : full);
		return true;
	}
}
