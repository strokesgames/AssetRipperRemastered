using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using System.Globalization;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Predicts the GUID and fileID a Unity project export gives each MonoScript, without exporting.
/// </summary>
/// <remarks>
/// Script GUIDs are deterministic hashes, so the prediction is exact: it uses the same <see cref="ScriptExporter"/>
/// that the export creates, with the same package plan and Just Make It Compile assembly sets.
/// </remarks>
internal sealed class ScriptGuidResolver
{
	private readonly ScriptExporter exporter;

	/// <summary>
	/// Creates the resolver for <paramref name="gameData"/> with the current <paramref name="settings"/>.
	/// </summary>
	public ScriptGuidResolver(GameData gameData, FullConfiguration settings)
	{
		SettingsKey = GetSettingsKey(settings);
		FullConfiguration copy = McpSettings.CopyForExport(settings, gameData.ProjectVersion);
		PackageRestorationPlan? plan = null;
		IReadOnlySet<string>? shelled = null;
		IReadOnlySet<string>? compiled = null;
		if (ScriptRecoveryReportPostExporter.IsNeeded(settings))
		{
			// The export creates its script exporter the same way when a script recovery feature is on.
			ScriptRecoveryContext recovery = ScriptRecoveryContext.Get(gameData, settings);
			plan = recovery.EnsurePackagePlan(settings);
			shelled = recovery.ShellReport?.Assemblies.Where(a => a.Shelled).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
			compiled = recovery.ShellReport?.Assemblies.Where(a => a.KeptCompiled).Select(a => a.Name).ToHashSet(StringComparer.Ordinal);
		}
		exporter = new ScriptExporter(gameData.AssemblyManager, copy, plan, shelled, compiled);
	}

	/// <summary>
	/// The settings this resolver was created with, as compared by <see cref="GetSettingsKey(FullConfiguration)"/>.
	/// </summary>
	public string SettingsKey { get; }

	/// <summary>
	/// The package plan the resolver uses; empty unless Restore Package Script References is on.
	/// </summary>
	public PackageRestorationPlan PackagePlan => exporter.PackagePlan;

	/// <summary>
	/// The GUID, fileID and export kind of <paramref name="script"/>.
	/// </summary>
	public ScriptMapping Resolve(IMonoScript script)
	{
		AssemblyExportType type = exporter.GetExportType(script);
		MetaPtr pointer = exporter.CreateExportPointer(script);
		return new ScriptMapping(pointer.GUID.ToString(), pointer.FileID, Describe(type), pointer.GUID == UnityGuid.MissingReference || pointer.GUID.IsZero);
	}

	/// <summary>
	/// How an assembly is exported: <c>decompiled</c>, <c>dll</c>, <c>builtin</c> or <c>package</c>.
	/// </summary>
	public string GetExportKind(string assemblyName) => Describe(exporter.GetExportType(assemblyName));

	/// <summary>
	/// A key of the settings that change script GUIDs.
	/// </summary>
	public static string GetSettingsKey(FullConfiguration settings)
	{
		return string.Create(CultureInfo.InvariantCulture, $"{settings.ExportSettings.ScriptExportMode}|{settings.ExportSettings.RestorePackageScriptReferences}|{settings.ExportSettings.JustMakeItCompile}|{settings.ImportSettings.ScriptContentLevel}");
	}

	private static string Describe(AssemblyExportType type) => type switch
	{
		AssemblyExportType.Decompile => "decompiled",
		AssemblyExportType.Save => "dll",
		AssemblyExportType.Skip => "builtin",
		AssemblyExportType.Package => "package",
		_ => type.ToString(),
	};

	/// <summary>
	/// Where a script points in the exported project.
	/// </summary>
	/// <param name="Guid">The GUID of the script or assembly file.</param>
	/// <param name="FileId">The fileID within that file.</param>
	/// <param name="ExportKind">How the script's assembly is exported.</param>
	/// <param name="Missing">True when the export writes a missing reference.</param>
	internal readonly record struct ScriptMapping(string Guid, long FileId, string ExportKind, bool Missing);
}
