using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Adds an alias such as <c>using Debug = UnityEngine.Debug;</c> where the C# compiler would otherwise report error CS0104.
/// </summary>
/// <remarks>
/// The decompiler writes a name in full if it means more than one type, but it only knows the types that are in the game. IL2CPP removes
/// <c>System.Diagnostics.Debug</c> if nothing uses it, and in the exported project it is there again. An iterator is enough to need
/// <c>using System.Diagnostics;</c>, so every recovered call of <c>Debug.Log</c> next to one would not compile. See
/// <see cref="StrippedNames"/> for the names.
/// </remarks>
internal sealed class StrippedNameTransform : IAstTransform
{
	public void Run(AstNode rootNode, TransformContext context)
	{
		if (rootNode is not SyntaxTree tree || tree.Children.OfType<UsingDeclaration>().LastOrDefault() is not { } lastImport)
		{
			return;
		}
		string[] imports = [.. tree.Children.OfType<UsingDeclaration>().Select(u => u.Namespace)];
		SortedDictionary<string, string> aliases = new(StringComparer.Ordinal);
		foreach (SimpleType node in tree.Descendants.OfType<SimpleType>())
		{
			string name = node.Identifier ?? "";
			if (!aliases.ContainsKey(name)
				&& node.TypeArguments.Count == 0
				&& node.GetResolveResult().Type is { DeclaringType: null, TypeParameterCount: 0 } type
				&& string.Equals(type.Name, name, StringComparison.Ordinal)
				&& imports.Contains(type.Namespace, StringComparer.Ordinal)
				&& imports.Any(i => !string.Equals(i, type.Namespace, StringComparison.Ordinal) && StrippedNames.Contains(i, name))
				&& !IsInside(node, type.Namespace))
			{
				aliases.Add(name, type.Namespace);
			}
		}
		foreach ((string name, string @namespace) in aliases.Reverse())
		{
			tree.Members.InsertAfter(lastImport, new UsingAliasDeclaration(name, $"{@namespace}.{name}"));
		}
	}

	/// <summary>
	/// Whether code is in a namespace or in one below it, whose types come before all imported ones.
	/// </summary>
	private static bool IsInside(AstNode node, string @namespace)
	{
		return node.Ancestors.OfType<NamespaceDeclaration>().Any(n => $"{n.FullName}.".StartsWith($"{@namespace}.", StringComparison.Ordinal));
	}
}
