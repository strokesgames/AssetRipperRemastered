using AsmResolver.DotNet;
using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.Scripts.AssemblyDefinitions;

public static class AssemblyDefinitionExporter
{
	/// <param name="usedAssemblies">
	/// The assemblies the code uses, or null. The module in memory does not list them all if Cpp2IL built it.
	/// </param>
	public static void Export(AssemblyDefinitionDetails details, FileSystem fileSystem, Dictionary<string, UnityGuid> referenceAssemblies, IEnumerable<string>? usedAssemblies = null)
	{
		string assetPath = fileSystem.Path.Join(details.OutputFolder, $"{SafeFileName.Get(details.AssemblyName)}.asmdef");

		AssemblyDefinitionAsset asset = new AssemblyDefinitionAsset(details.AssemblyName);
		ModuleDefinition? module = details.Assembly?.ManifestModule;
		if (module is not null)
		{
			foreach (AssemblyReference reference in module.AssemblyReferences)
			{
				if (reference.Name is null || referenceAssemblies.ContainsKey(reference.Name))
				{
					continue;
				}

				asset.References.Add(reference.Name);
			}
		}
		foreach (string name in usedAssemblies ?? [])
		{
			if (!referenceAssemblies.ContainsKey(name) && !asset.References.Contains(name))
			{
				asset.References.Add(name);
			}
		}

		string assetData = JsonSerializer.Serialize(asset, AssemblyDefinitionSerializerContext.Default.AssemblyDefinitionAsset);
		fileSystem.File.WriteAllText(assetPath, assetData);
	}
}
