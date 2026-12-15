using AssetRipper.Export.Configuration;
using AssetRipper.Import.Configuration;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Turns what is known about a game, its settings and its last export into findings with suggested fixes.
/// </summary>
/// <remarks>
/// The rules come from the known limitations of the script recovery features and from the validation on the corpus and
/// real games. They are suggestions: a fix names the settings that address the finding, and the caller decides whether
/// to apply them with <c>settings_update</c>. Nothing is changed automatically.
/// </remarks>
internal static class RecoveryFindings
{
	/// <summary>
	/// Evaluates every rule.
	/// </summary>
	public static List<Finding> Evaluate(RecoveryEvidence evidence)
	{
		List<Finding> findings = [];
		ExportSettings export = evidence.Settings.ExportSettings;
		ImportSettings import = evidence.Settings.ImportSettings;

		if (evidence.Backend == "Unknown" && evidence.ScriptLoadProblem is { } scriptLoadProblem)
		{
			findings.Add(new Finding("error", "AssembliesUnreadable",
				$"The script assemblies could not be read, so scripts export as empty stubs. {scriptLoadProblem} No setting fixes it.",
				evidence.AssemblyManagerFailures > 0 ? evidence.AssemblyManagerFailures : 1, [], null, false, "Check log_summary contains='IL2CPP metadata'."));
		}
		else if (evidence.Backend == "Unknown" && evidence.AssemblyManagerFailures > 0)
		{
			findings.Add(new Finding("error", "AssembliesUnreadable",
				"The script assemblies could not be read, so scripts export as empty stubs. This usually means encrypted or modified IL2CPP metadata; no setting fixes it.",
				evidence.AssemblyManagerFailures, [], null, false, "Check log_summary contains='assembly manager'."));
		}
		if (evidence.MissingReferences > 0)
		{
			if (!export.RestorePackageScriptReferences && evidence.PackageAssemblies > 0)
			{
				findings.Add(new Finding("warning", "MissingPackageScripts",
					$"{evidence.MissingReferences} MonoBehaviours reference missing scripts, and {evidence.PackageAssemblies} assemblies belong to Unity packages.",
					evidence.MissingReferences, evidence.MissingExamples, Settings(("RestorePackageScriptReferences", true)), false, "Export again after the change."));
			}
			else
			{
				findings.Add(new Finding("warning", "MissingScripts",
					$"{evidence.MissingReferences} MonoBehaviours reference scripts that are not in the exported project.",
					evidence.MissingReferences, evidence.MissingExamples, null, false, "recovery_report include=missing lists them; script_get explains each script's mapping."));
			}
		}
		if (evidence.DecompilerErrors > 0 && !export.JustMakeItCompile)
		{
			findings.Add(new Finding("warning", "DecompilerErrors",
				$"{evidence.DecompilerErrors} methods could not be decompiled and will not compile in Unity.",
				evidence.DecompilerErrors, evidence.DecompilerErrorExamples, Settings(("JustMakeItCompile", true)), true,
				"Just Make It Compile keeps serialized fields and stubs logic; it is applied while loading."));
		}
		if (evidence.NetcodeAssemblies.Count > 0 && export.ScriptExportMode == ScriptExportMode.Decompiled && !export.JustMakeItCompile)
		{
			findings.Add(new Finding("warning", "PostProcessedNetworking",
				$"{string.Join(", ", evidence.NetcodeAssemblies)} rely on IL post-processing; decompiled code that uses them often does not compile, such as Netcode's RPC handlers (CS1540).",
				evidence.NetcodeAssemblies.Count, evidence.NetcodeAssemblies, Settings(("JustMakeItCompile", true)), true, "Or set ScriptExportMode to Hybrid."));
		}
		if (evidence.Backend == "IL2Cpp" && import.ScriptContentLevel < ScriptContentLevel.Level3)
		{
			findings.Add(new Finding("info", "Il2CppStubs",
				"IL2CPP method bodies are exported as stubs at this Script Content Level.",
				evidence.MonoScripts, [], Settings(("ScriptContentLevel", "Level3")), true,
				"Level 3 recovers verified bodies; native analysis needs the x86-64 libil2cpp.so (load the x86-64 APK)."));
		}
		if (evidence.NativeAnalysisAvailable == false)
		{
			findings.Add(new Finding("info", "NativeAnalysisUnavailable",
				"Level 3 could not analyze native code for this instruction set, so only compiler-generated bodies were recovered.",
				1, [], null, false, "Load the x86-64 build (APK with lib/x86_64) to recover more bodies."));
		}
		if (evidence.MissingDependencyWarnings > 0)
		{
			findings.Add(new Finding("warning", "MissingDependencies",
				$"{evidence.MissingDependencyWarnings} 'Dependency wasn't found' warnings: some files reference data that was not loaded.",
				evidence.MissingDependencyWarnings, evidence.MissingDependencyExamples, null, true,
				evidence.LoadedApk ? "The APK is probably split: load it with its OBB files (game_load apk=... obbs=[...])." : "Load the whole game folder, including all data and bundle files."));
		}
		if (evidence.Unreadable > 0 && !export.ExportUnreadableAssets)
		{
			findings.Add(new Finding("info", "UnreadableAssets",
				$"{evidence.Unreadable} assets could not be read and are left out of the export.",
				evidence.Unreadable, [], Settings(("ExportUnreadableAssets", true)), false, "They are then exported as raw data."));
		}
		if (evidence.FailedFiles > 0)
		{
			findings.Add(new Finding("warning", "FailedFiles",
				$"{evidence.FailedFiles} files failed to load.",
				evidence.FailedFiles, [], null, false, "failed_files includeStackTrace=true shows why."));
		}
		if (evidence.Structureless > 0)
		{
			findings.Add(new Finding("info", "MonoBehavioursWithoutStructure",
				$"{evidence.Structureless} MonoBehaviours have no readable serialized structure; their fields are exported empty.",
				evidence.Structureless, evidence.StructurelessExamples, null, false,
				"Usually a missing or mismatched script assembly; failed_files lists the scripts."));
		}
		if (evidence.BitmapWarnings > 0)
		{
			findings.Add(new Finding("info", "TextureConversion",
				$"{evidence.BitmapWarnings} textures could not be converted to images (often TextMeshPro atlases); they are exported as Unity assets.",
				evidence.BitmapWarnings, [], null, false, null));
		}
		return findings;
	}

	/// <summary>
	/// Writes the findings as a JSON array.
	/// </summary>
	public static void Write(Utf8JsonWriter json, IEnumerable<Finding> findings, int maxExamples)
	{
		json.WriteStartArray("findings");
		foreach (Finding finding in findings)
		{
			json.WriteStartObject();
			json.WriteString("severity", finding.Severity);
			json.WriteString("code", finding.Code);
			json.WriteString("message", finding.Message);
			json.WriteStartObject("evidence");
			json.WriteNumber("count", finding.Count);
			if (finding.Examples.Count > 0)
			{
				json.WriteStartArray("examples");
				foreach (string example in finding.Examples.Take(maxExamples))
				{
					json.WriteStringValue(McpText.Truncate(example, 240));
				}
				json.WriteEndArray();
			}
			json.WriteEndObject();
			if (finding.Fix is not null || finding.Action is not null)
			{
				json.WriteStartObject("fix");
				if (finding.Fix is not null)
				{
					json.WriteStartObject("settings");
					foreach ((string name, object value) in finding.Fix)
					{
						if (value is bool b)
						{
							json.WriteBoolean(name, b);
						}
						else
						{
							json.WriteString(name, value.ToString());
						}
					}
					json.WriteEndObject();
				}
				json.WriteBoolean("requiresReload", finding.RequiresReload);
				if (finding.Action is not null)
				{
					json.WriteString("action", finding.Action);
				}
				json.WriteEndObject();
			}
			json.WriteEndObject();
		}
		json.WriteEndArray();
	}

	private static Dictionary<string, object> Settings(params (string Name, object Value)[] values)
	{
		return values.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);
	}

	/// <summary>
	/// One finding.
	/// </summary>
	/// <param name="Severity">error, warning or info.</param>
	/// <param name="Code">A stable code.</param>
	/// <param name="Message">What was found.</param>
	/// <param name="Count">How many items it concerns.</param>
	/// <param name="Examples">Up to a few examples.</param>
	/// <param name="Fix">Settings that address it, or null.</param>
	/// <param name="RequiresReload">True if the game must be loaded again for the fix to apply.</param>
	/// <param name="Action">What to do next, or null.</param>
	internal sealed record Finding(string Severity, string Code, string Message, long Count, IReadOnlyList<string> Examples, Dictionary<string, object>? Fix, bool RequiresReload, string? Action);
}

/// <summary>
/// The facts the recovery findings are derived from.
/// </summary>
internal sealed class RecoveryEvidence
{
	/// <summary>
	/// Creates the evidence for the given settings.
	/// </summary>
	public RecoveryEvidence(FullConfiguration settings)
	{
		Settings = settings;
	}

	/// <summary>
	/// The current settings.
	/// </summary>
	public FullConfiguration Settings { get; }

	/// <summary>
	/// Mono, IL2Cpp or Unknown; empty when no game is loaded.
	/// </summary>
	public string Backend { get; set; } = "";

	/// <summary>
	/// True if the game was loaded from an APK.
	/// </summary>
	public bool LoadedApk { get; set; }

	/// <summary>
	/// The number of MonoScripts.
	/// </summary>
	public int MonoScripts { get; set; }

	/// <summary>
	/// Missing script references in the export.
	/// </summary>
	public long MissingReferences { get; set; }

	/// <summary>
	/// Examples of missing references.
	/// </summary>
	public List<string> MissingExamples { get; } = [];

	/// <summary>
	/// Assemblies that belong to Unity packages.
	/// </summary>
	public int PackageAssemblies { get; set; }

	/// <summary>
	/// Methods the decompiler could not translate.
	/// </summary>
	public long DecompilerErrors { get; set; }

	/// <summary>
	/// Examples of decompiler errors.
	/// </summary>
	public List<string> DecompilerErrorExamples { get; } = [];

	/// <summary>
	/// Networking assemblies that rely on IL post-processing.
	/// </summary>
	public List<string> NetcodeAssemblies { get; } = [];

	/// <summary>
	/// Whether Level 3 could analyze native code, or null without a Level 3 report.
	/// </summary>
	public bool? NativeAnalysisAvailable { get; set; }

	/// <summary>
	/// Assets that could not be read.
	/// </summary>
	public int Unreadable { get; set; }

	/// <summary>
	/// Files that failed to load.
	/// </summary>
	public int FailedFiles { get; set; }

	/// <summary>
	/// MonoBehaviours without structure.
	/// </summary>
	public int Structureless { get; set; }

	/// <summary>
	/// Examples of scripts whose MonoBehaviours have no structure.
	/// </summary>
	public List<string> StructurelessExamples { get; } = [];

	/// <summary>
	/// "Dependency wasn't found" warnings.
	/// </summary>
	public long MissingDependencyWarnings { get; set; }

	/// <summary>
	/// Examples of missing dependencies.
	/// </summary>
	public List<string> MissingDependencyExamples { get; } = [];

	/// <summary>
	/// "Could not initialize assembly manager" errors.
	/// </summary>
	public long AssemblyManagerFailures { get; set; }

	/// <summary>
	/// Why no scripts were loaded, when the game's IL2CPP metadata explains it; otherwise null.
	/// </summary>
	public string? ScriptLoadProblem { get; set; }

	/// <summary>
	/// "Unable to convert ... to bitmap" warnings.
	/// </summary>
	public long BitmapWarnings { get; set; }
}
