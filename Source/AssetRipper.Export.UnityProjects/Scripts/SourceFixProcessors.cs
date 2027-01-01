using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// The processors that change the assemblies of a game so that their decompiled source compiles.
/// </summary>
internal static class SourceFixProcessors
{
	/// <summary>
	/// The ones that have to see the names from before <see cref="ObfuscationRepairProcessor"/>.
	/// </summary>
	public static IEnumerable<IAssetProcessor> BeforeObfuscationRepair(FullConfiguration settings)
	{
		yield return new GenericTypeNameProcessor(GetProjectAssemblies);
		yield return new AccessorNameProcessor(GetProjectAssemblies);
	}

	/// <summary>
	/// The ones that need the recovered code, after <see cref="UnmanagedConstraintRecoveryProcessor"/>.
	/// </summary>
	public static IEnumerable<IAssetProcessor> AfterRecovery(FullConfiguration settings)
	{
		// With the repair on, a Mono game is read like before, so that the repair decides as it was tested.
		yield return new AttributePropertyProcessor(GetProjectAssemblies, settings.ExportSettings.RepairExportedProject);
		yield return new PointerStubProcessor(GetProjectAssemblies);
		yield return new SameSignatureProcessor(GetProjectAssemblies);
		yield return new NestedTypeAccessProcessor(gameData => GetSourceAssemblies(gameData, settings));
	}

	/// <summary>
	/// The assemblies that the project gets as source or as a library. Unity brings the others along.
	/// </summary>
	private static HashSet<string> GetProjectAssemblies(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		if (!manager.IsSet)
		{
			return [];
		}
		Dictionary<string, UnityGuid> referenceAssemblies = ReferenceAssemblies.GetReferenceAssemblies(manager, gameData.ProjectVersion);
		return manager.GetAssemblies()
			.Select(assembly => assembly.Name?.Value ?? "")
			.Where(name => !referenceAssemblies.ContainsKey(name) && !ScriptAssemblyClassifier.IsEngineInternal(name))
			.ToHashSet(StringComparer.Ordinal);
	}

	/// <summary>
	/// The assemblies that the project gets as source.
	/// </summary>
	private static HashSet<string> GetSourceAssemblies(GameData gameData, FullConfiguration settings)
	{
		HashSet<string> names = GetProjectAssemblies(gameData);
		names.RemoveWhere(name => settings.ExportSettings.ScriptExportMode switch
		{
			ScriptExportMode.Decompiled => false,
			ScriptExportMode.Hybrid => !ReferenceAssemblies.IsPredefinedAssembly(name),
			_ => true,
		});
		return names;
	}
}
