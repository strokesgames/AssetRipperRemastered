using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Processing;

namespace AssetRipper.Export.UnityProjects.Project;

public class PackageManifestPostExporter : IPostExporter
{
	public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
	{
		string packagesDirectory = fileSystem.Path.Join(settings.ProjectRootPath, "Packages");
		fileSystem.Directory.Create(packagesDirectory);
		string path = fileSystem.Path.Join(packagesDirectory, "manifest.json");
		PackageManifest manifest = CreateManifest(settings.Version);
		if (settings.ExportSettings.RestorePackageScriptReferences)
		{
			foreach ((string package, string version) in ScriptRecoveryContext.Get(gameData, settings).PackagePlan.Dependencies)
			{
				manifest.Dependencies[package] = version;
			}
		}
		using Stream stream = fileSystem.File.Create(path);
		manifest.Save(stream);
	}

	protected virtual PackageManifest CreateManifest(UnityVersion version)
	{
		return BuiltInPackageModules.Apply(PackageManifest.CreateDefault(version), version);
	}
}
