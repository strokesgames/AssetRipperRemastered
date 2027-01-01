using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Gives generic types the number of their type parameters back, as in <c>Cache`2</c>, if an obfuscator removed it from the name.
/// </summary>
/// <remarks>
/// The decompiler looks for a type of another assembly by its name and this number. It finds nothing without the number and writes the
/// type without its arguments, which does not compile (CS0246, CS0305).
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that may be changed, because the exported project gets them.</param>
public sealed class GenericTypeNameProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		ProjectTypes types = ProjectTypes.Find(manager, getAssemblies(gameData));
		List<TypeDefinition> unnumbered = [.. types.All.Where(IsUnnumbered)];
		if (unnumbered.Count == 0)
		{
			return;
		}

		KeptNames texts = KeptNames.Find(gameData, [.. unnumbered.SelectMany(type => (string[])[type.Name!.Value, type.FullName])]);
		HashSet<(string, string, string)> scripts = [.. gameData.GameBundle.FetchAssets()
			.OfType<IMonoScript>()
			.Select(script => (script.GetAssemblyNameFixed(), script.Namespace.String, script.ClassName_R.String))];
		MemberRenames renames = new();
		foreach (TypeDefinition type in unnumbered)
		{
			string name = type.Name!.Value;
			string newName = $"{name}`{GetParameterCount(type)}";
			if (!texts.Contains(name) && !texts.Contains(type.FullName)
				&& !scripts.Contains((type.DeclaringModule!.Assembly!.Name!.Value, type.Namespace?.Value ?? "", name))
				&& !HasNeighbor(type, newName))
			{
				renames.Set(type, newName);
			}
		}
		renames.Apply(manager);
		Logger.Info(LogCategory.Processing, $"{renames.Count} generic types got the number of their type parameters back.");
	}

	private static bool IsUnnumbered(TypeDefinition type)
	{
		return type.Name is { } name && !name.Value.Contains('`') && GetParameterCount(type) > 0;
	}

	/// <summary>
	/// A nested type repeats the type parameters of the type around it, and its name does not count them.
	/// </summary>
	private static int GetParameterCount(TypeDefinition type)
	{
		return type.GenericParameters.Count - (type.DeclaringType?.GenericParameters.Count ?? 0);
	}

	private static bool HasNeighbor(TypeDefinition type, string name)
	{
		return type.DeclaringType is { } parent
			? parent.NestedTypes.Any(t => t.Name == name)
			: type.DeclaringModule!.TopLevelTypes.Any(t => t.Name == name && t.Namespace == type.Namespace);
	}
}
