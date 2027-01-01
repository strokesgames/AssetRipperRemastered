using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_1045;
using AssetRipper.SourceGenerated.Classes.ClassID_114;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Exports the VR settings of a game in the format of its restored packages, so that they survive the opening of the project.
/// </summary>
/// <remarks>
/// Only a project that gets the package <c>com.unity.xr.management</c> is changed. With the game's own assemblies in the project there is
/// no editor part that could replace or use the settings, so they stay as they are in the game.
/// </remarks>
internal static class XrSettingsExport
{
	private const string OculusKey = "Unity.XR.Oculus.Settings";
	private const string OculusClassName = "OculusSettings";

	/// <summary>
	/// Adds the exporters for the VR settings if the game has some and the project gets their package.
	/// </summary>
	/// <remarks>
	/// The settings of each package are handled on their own. A game that creates its loaders in code has settings of the Oculus plugin,
	/// but none of XR Plug-in Management.
	/// </remarks>
	public static void Attach(ProjectExporter projectExporter, GameData gameData, PackageRestorationPlan plan)
	{
		if (!plan.IsRestored(PerBuildTargetFormat.General.AssemblyName))
		{
			return;
		}
		try
		{
			XrSettingsFinder finder = new(gameData.GameBundle, plan);
			XrSettingsExporter settingsExporter = new();
			ConfigObjectsExporter configObjects = new();
			List<string> exported = [];
			foreach (PerBuildTargetFormat format in PerBuildTargetFormat.All)
			{
				if (finder.Find(format) is { } settings)
				{
					AddFile(settingsExporter, configObjects, settings);
					exported.Add($"{format.ValueClassName} for {settings.Platform}");
				}
			}
			if (finder.FindSingle("Unity.XR.Oculus", "Unity.XR.Oculus", OculusClassName) is { } oculus)
			{
				// These are a file of their own in the package too. It only has to know which one.
				configObjects.Add(OculusKey, container => container.CreateExportPointer(oculus));
				exported.Add(OculusClassName);
			}
			if (exported.Count == 0)
			{
				return;
			}
			projectExporter.OverrideExporter<IMonoBehaviour>(settingsExporter);
			projectExporter.OverrideExporter<IEditorBuildSettings>(configObjects);
			Logger.Info(LogCategory.Export, $"The VR settings are exported in the format of their packages: {string.Join(", ", exported)}");
		}
		catch (Exception ex) when (ex is not OutOfMemoryException)
		{
			Logger.Error(LogCategory.Export, "The VR settings are exported as in the game, because they could not be converted. Unity may lose the VR loaders when the project is opened.", ex);
		}
	}

	private static void AddFile(XrSettingsExporter settingsExporter, ConfigObjectsExporter configObjects, PerBuildTargetSettings settings)
	{
		PerBuildTargetExportCollection collection = settingsExporter.Add(settings);
		configObjects.Add(settings.Format.ConfigKey, _ => collection.MainPointer);
	}
}
