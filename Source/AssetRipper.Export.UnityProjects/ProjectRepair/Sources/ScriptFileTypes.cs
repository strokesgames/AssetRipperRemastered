using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

/// <summary>
/// Finds out what of the game belongs to a script file.
/// </summary>
internal static class ScriptFileTypes
{
	/// <summary>
	/// The folders below <c>Assets</c> that have the scripts of the assemblies.
	/// </summary>
	private static readonly string[] ScriptFolders = ["Assets/Scripts/", "Assets/Plugins/"];

	/// <summary>
	/// The path of a script inside of the folder of its assembly, such as <c>Game/Door.cs</c>.
	/// </summary>
	/// <param name="assembly">The name of the assembly.</param>
	/// <param name="relativePath">The file, relative to the project.</param>
	/// <returns>The path, or null if the file is not in the folder that the export uses for this assembly.</returns>
	public static string? GetPathInAssembly(string assembly, string relativePath)
	{
		foreach (string folder in ScriptFolders)
		{
			string start = $"{folder}{assembly}/";
			if (relativePath.StartsWith(start, StringComparison.OrdinalIgnoreCase))
			{
				return relativePath[start.Length..];
			}
		}
		return null;
	}

	/// <summary>
	/// The methods of all types in a file.
	/// </summary>
	/// <remarks>
	/// The classes for lambda expressions and iterators belong to them, although the file does not show them.
	/// </remarks>
	/// <param name="tree">The file as the decompiler gave it.</param>
	/// <returns>Their metadata tokens.</returns>
	public static IReadOnlySet<int> GetMethods(SyntaxTree tree)
	{
		HashSet<int> methods = [];
		foreach (EntityDeclaration declaration in tree.DescendantNodes(node => node is SyntaxTree or NamespaceDeclaration).OfType<EntityDeclaration>())
		{
			if (declaration.GetSymbol() is ITypeDefinition { ParentModule.MetadataFile.Metadata: { } metadata } type && !type.MetadataToken.IsNil)
			{
				AddMethods(metadata, (TypeDefinitionHandle)type.MetadataToken, methods);
			}
		}
		return methods;
	}

	private static void AddMethods(MetadataReader metadata, TypeDefinitionHandle handle, HashSet<int> methods)
	{
		TypeDefinition type = metadata.GetTypeDefinition(handle);
		foreach (MethodDefinitionHandle method in type.GetMethods())
		{
			methods.Add(MetadataTokens.GetToken(method));
		}
		foreach (TypeDefinitionHandle nested in type.GetNestedTypes())
		{
			AddMethods(metadata, nested, methods);
		}
	}
}
