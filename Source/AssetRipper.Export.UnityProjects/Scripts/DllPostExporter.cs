using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Processing;

namespace AssetRipper.Export.UnityProjects.Scripts;

public class DllPostExporter : IPostExporter
{
	public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
	{
		Logger.Info(LogCategory.Export, "Saving game assemblies...");
		IAssemblyManager assemblyManager = gameData.AssemblyManager;
		AssemblyDefinition[] assemblies = assemblyManager.GetAssemblies().ToArray();
		if (assemblies.Length != 0)
		{
			string outputDirectory = fileSystem.Path.Join(settings.AuxiliaryFilesPath, "GameAssemblies");

			fileSystem.Directory.Create(outputDirectory);
			SkipReport skipped = SkipReport.ForExport(gameData.GameBundle);
			foreach (AssemblyDefinition assembly in assemblies.Where(a => a.HasName(skipped)))
			{
				string filepath = fileSystem.Path.Join(outputDirectory, SpecialFileNames.AddAssemblyFileExtension(SafeFileName.Get(assembly.Name!)));
				assemblyManager.TrySaveAssembly(assembly, filepath, fileSystem, skipped);
			}
		}
	}
}
