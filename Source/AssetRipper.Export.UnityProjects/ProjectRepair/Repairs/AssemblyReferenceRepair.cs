using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Adds a missing assembly to an assembly definition, or a missing engine module to the manifest.
/// </summary>
internal sealed class AssemblyReferenceRepair : IScriptRepair
{
	public string Name => "AssemblyReference";

	public RepairLevel Level => RepairLevel.Reference;

	public bool Handles(string code)
	{
		return code is "CS0012" or "CS1069" or "CS1070" or "CS7069" or "CS0103" or "CS0234" or "CS0246";
	}

	public RepairChange? TryRepair(RepairPlace place)
	{
		string? description = place.Message.Code switch
		{
			"CS0012" or "CS1069" or "CS1070" => AddNamedAssembly(place),
			"CS7069" => AddMovedType(place),
			_ => RepairNodes.GetTypeName(place.GetPath()) is { Type: { } type } && type.GetDefinition()?.ParentModule is { } module ? Add(place, module.AssemblyName, false) : null,
		};
		return description is null ? null : new RepairChange(RepairEffect.SameCode, description, []);
	}

	/// <summary>
	/// The message names the assembly.
	/// </summary>
	private static string? AddNamedAssembly(RepairPlace place)
	{
		if (CompilerText.GetAssembly(place.Message.Text) is not { } assembly)
		{
			return null;
		}
		// Only the context knows whether the editor has a library. The compiler stops if it does not get one that it was told to use.
		return Add(place, assembly, false)
			?? (FindType(place) is { } type && string.Equals(place.Context.FindLibrary(type.FullName), assembly, StringComparison.OrdinalIgnoreCase) ? Add(place, assembly, true) : null);
	}

	/// <summary>
	/// The type is in another assembly now, which the message does not name. For example, <c>UnityEngine.dll</c> only says that
	/// <c>Rigidbody</c> is in the physics module, and the project does not have this module.
	/// </summary>
	private static string? AddMovedType(RepairPlace place)
	{
		return FindType(place) is { } type && place.Context.FindLibrary(type.FullName) is { } library ? Add(place, library, true) : null;
	}

	private static string? Add(RepairPlace place, string assembly, bool isFramework)
	{
		return ProjectReferences.Add(place.Context, place.Script.Assembly, assembly, isFramework);
	}

	/// <summary>
	/// The type that the message names without its namespace, from the types of the code at the error.
	/// </summary>
	private static IType? FindType(RepairPlace place)
	{
		if (CompilerText.GetNames(place.Message.Text) is not [{ } name, ..] || place.GetPath() is not [_, ..] path)
		{
			return null;
		}
		int end = name.IndexOf('<', StringComparison.Ordinal);
		string shortName = end < 0 ? name : name[..end];
		AstNode around = path.FirstOrDefault(node => node is Statement or EntityDeclaration) ?? path[0];
		return around.DescendantsAndSelf
			.Select(node => node.GetResolveResult().Type)
			.Concat(path.Select(node => node.GetResolveResult().Type))
			.SelectMany(type => new[] { type }.Concat(type.TypeArguments))
			.FirstOrDefault(type => string.Equals(type.Name, shortName, StringComparison.Ordinal) && type.GetDefinitionOrUnknown() is not null);
	}
}
