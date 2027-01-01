using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.ScriptRecovery.JustMakeItCompile;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Export.UnityProjects.XrSettings;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Reports;

/// <summary>
/// Validates the exported script references and writes the script recovery report to AuxiliaryFiles/ScriptRecovery.
/// </summary>
/// <remarks>
/// Runs only when one of the script recovery features is used, so default exports are unchanged.
/// </remarks>
public sealed class ScriptRecoveryReportPostExporter : IPostExporter
{
	private const int MaxListedReferences = 500;

	public static bool IsNeeded(FullConfiguration settings)
	{
		return settings.ExportSettings.JustMakeItCompile
			|| settings.ExportSettings.RestorePackageScriptReferences
			|| settings.ImportSettings.ScriptContentLevel == ScriptContentLevel.Level3;
	}

	public void DoPostExport(GameData gameData, FullConfiguration settings, FileSystem fileSystem)
	{
		if (!IsNeeded(settings))
		{
			return;
		}
		Logger.Info(LogCategory.Export, "Validating script references...");
		ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, settings);
		PackageRestorationPlan plan = context.EnsurePackagePlan(settings);

		ScriptExporter exporter = new(gameData.AssemblyManager, settings, plan);
		Dictionary<string, string> exportedGuids = new(StringComparer.OrdinalIgnoreCase);
		foreach (IMonoScript script in gameData.GameBundle.FetchAssets().OfType<IMonoScript>())
		{
			MetaPtr pointer = exporter.CreateExportPointer(script);
			exportedGuids.TryAdd(pointer.GUID.ToString(), $"{Describe(script)} ({script.GetAssemblyNameFixed()}, {exporter.GetExportType(script)})");
		}

		HashSet<string> builtIn = new(StringComparer.OrdinalIgnoreCase)
		{
			"0000000000000000d000000000000000",
			"0000000000000000e000000000000000",
			"0000000000000000f000000000000000",
		};
		foreach (UnityGuid guid in context.ReferenceAssemblies.Values)
		{
			builtIn.Add(guid.ToString());
		}

		MissingScriptScanner.ScanResult scan = MissingScriptScanner.Scan(
			fileSystem,
			settings.ProjectRootPath,
			guid => plan.TryGetScriptByGuid(UnityGuid.Parse(guid), out var script)
				? (script.Package, string.IsNullOrEmpty(script.Namespace) ? script.Class : $"{script.Namespace}.{script.Class}")
				: PerBuildTargetFormat.FindScript(UnityGuid.Parse(guid)),
			builtIn,
			guid => exportedGuids.TryGetValue(guid, out string? description) ? description : null);

		string directory = fileSystem.Path.Join(settings.AuxiliaryFilesPath, "ScriptRecovery");
		fileSystem.Directory.Create(directory);
		fileSystem.File.WriteAllText(fileSystem.Path.Join(directory, "ScriptRecoveryReport.md"), CreateMarkdown(settings, context, scan));
		using (Stream stream = fileSystem.File.Create(fileSystem.Path.Join(directory, "ScriptRecoveryReport.json")))
		{
			WriteJson(stream, settings, context, scan);
		}
		Logger.Info(LogCategory.Export, $"Script references: {scan.References.Count} total, {scan.Count(MissingScriptScanner.ReferenceKind.Missing)} missing, {scan.Count(MissingScriptScanner.ReferenceKind.PackageScript)} package scripts");
	}

	private static string Describe(IMonoScript script)
	{
		string ns = script.Namespace.String;
		return ns.Length == 0 ? script.ClassName_R.String : $"{ns}.{script.ClassName_R}";
	}

	private static string CreateMarkdown(FullConfiguration settings, ScriptRecoveryContext context, MissingScriptScanner.ScanResult scan)
	{
		StringBuilder md = new();
		md.AppendLine("# Script recovery report");
		md.AppendLine();
		md.AppendLine($"- Unity version: {context.Version}");
		md.AppendLine($"- Script Content Level: {settings.ImportSettings.ScriptContentLevel}");
		md.AppendLine($"- Script export mode: {settings.ExportSettings.ScriptExportMode}");
		md.AppendLine($"- Just Make It Compile: {settings.ExportSettings.JustMakeItCompile}");
		md.AppendLine($"- Restore Package Script References: {settings.ExportSettings.RestorePackageScriptReferences}");
		if (context.ScriptLoadProblem is { } scriptLoadProblem)
		{
			md.AppendLine($"- Scripts were not loaded: {scriptLoadProblem}");
		}
		md.AppendLine();

		md.AppendLine("## Assembly ownership");
		md.AppendLine();
		md.AppendLine("| Assembly | Ownership | Export |");
		md.AppendLine("|---|---|---|");
		foreach ((string assembly, ScriptOwnership owner) in context.Ownership.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			string export = context.PackagePlan.IsRestored(assembly) ? "restored package" : "";
			md.AppendLine($"| {assembly} | {owner} | {export} |");
		}
		md.AppendLine();

		if (settings.ExportSettings.RestorePackageScriptReferences)
		{
			md.AppendLine("## Packages");
			md.AppendLine();
			md.AppendLine($"Package resolution took {context.PackageResolutionTime.TotalMilliseconds:0} ms.");
			md.AppendLine();
			if (context.PackagePlanError is { } error)
			{
				md.AppendLine($"Package restoration failed, so every assembly was exported as before: {error}");
				md.AppendLine();
			}
			md.AppendLine("| Package | Assemblies | Version | Version evidence | Restored | Scripts mapped | Source | Reason |");
			md.AppendLine("|---|---|---|---|---|---|---|---|");
			foreach (PackageDecision decision in context.PackagePlan.Decisions)
			{
				md.AppendLine($"| {decision.PackageName} | {string.Join(", ", decision.Assemblies)} | {decision.Version ?? "-"} | {decision.VersionEvidence} | {(decision.Restored ? "yes" : "no")} | {decision.MappedScriptCount}/{decision.ScriptCount} | {decision.Source ?? "-"} | {decision.Reason} |");
			}
			md.AppendLine();
			foreach (PackageDecision decision in context.PackagePlan.Decisions.Where(d => d.UnresolvedScripts.Count > 0))
			{
				md.AppendLine($"Unresolved scripts in {decision.PackageName}:");
				foreach (string script in decision.UnresolvedScripts.Take(MaxListedReferences))
				{
					md.AppendLine($"- {script}");
				}
				md.AppendLine();
			}
		}

		if (context.ShellReport is { } shells)
		{
			AppendShellReport(md, shells);
		}

		if (context.Level3Report is { } level3)
		{
			AppendLevel3Report(md, level3);
		}

		if (context.DecompilerErrors.Count > 0)
		{
			md.AppendLine("## Decompiler errors");
			md.AppendLine();
			md.AppendLine("Methods the decompiler could not translate. Their bodies in the exported source contain the decompiler's error comment.");
			md.AppendLine();
			foreach (string error in context.DecompilerErrors.Order(StringComparer.Ordinal).Take(MaxListedReferences))
			{
				md.AppendLine($"- {error}");
			}
			md.AppendLine();
		}

		md.AppendLine("## MonoBehaviour script references in the exported project");
		md.AppendLine();
		md.AppendLine("| Kind | Count |");
		md.AppendLine("|---|---|");
		md.AppendLine($"| Total | {scan.References.Count} |");
		foreach (MissingScriptScanner.ReferenceKind kind in Enum.GetValues<MissingScriptScanner.ReferenceKind>())
		{
			md.AppendLine($"| {kind} | {scan.Count(kind)} |");
		}
		md.AppendLine($"| of which TextMeshPro | {scan.TmpReferences} |");
		md.AppendLine();
		List<MissingScriptScanner.ScriptReference> missing = scan.References.Where(r => r.Kind == MissingScriptScanner.ReferenceKind.Missing).ToList();
		if (missing.Count > 0)
		{
			md.AppendLine("### Missing script references");
			md.AppendLine();
			md.AppendLine("| Asset | GameObject | GUID | fileID | Script | Reason |");
			md.AppendLine("|---|---|---|---|---|---|");
			foreach (MissingScriptScanner.ScriptReference reference in missing.Take(MaxListedReferences))
			{
				md.AppendLine($"| {reference.AssetPath} | {reference.GameObjectPath} | {reference.Guid} | {reference.FileId} | {reference.Script ?? "unknown"} | {reference.Reason} |");
			}
			if (missing.Count > MaxListedReferences)
			{
				md.AppendLine($"| ... {missing.Count - MaxListedReferences} more | | | | | |");
			}
			md.AppendLine();
		}
		return md.ToString();
	}

	private static void AppendShellReport(StringBuilder md, ShellGenerationReport shells)
	{
		md.AppendLine("## Just Make It Compile");
		md.AppendLine();
		md.AppendLine("| Assembly | Ownership | Shelled | Reason |");
		md.AppendLine("|---|---|---|---|");
		foreach (ShellGenerationReport.AssemblyEntry entry in shells.Assemblies.OrderBy(a => a.Name, StringComparer.Ordinal))
		{
			md.AppendLine($"| {entry.Name} | {entry.Ownership} | {(entry.Shelled ? "yes" : "no")} | {entry.Reason} |");
		}
		md.AppendLine();
		md.AppendLine("| Measure | Count |");
		md.AppendLine("|---|---|");
		md.AppendLine($"| Types kept | {shells.TypesKept} |");
		md.AppendLine($"| Serializable types kept | {shells.SerializableTypesKept} |");
		md.AppendLine($"| Serialized fields kept | {shells.SerializedFieldsKept} |");
		md.AppendLine($"| Methods stubbed | {shells.MethodsStubbed} |");
		md.AppendLine($"| Compiler-generated accessors kept | {shells.AccessorsKept} |");
		md.AppendLine($"| Level 3 bodies in other assemblies stubbed | {shells.RecoveredBodiesStubbed} |");
		md.AppendLine($"| Constructors stubbed | {shells.ConstructorsStubbed} |");
		md.AppendLine($"| Static constructors removed | {shells.StaticConstructorsRemoved} |");
		md.AppendLine($"| IL post-processor members removed (Netcode for GameObjects) | {shells.PostProcessorMembersRemoved} |");
		md.AppendLine($"| Iterators stubbed (yield break) | {shells.IteratorsStubbed} |");
		md.AppendLine($"| Async methods stubbed | {shells.AsyncMethodsStubbed} |");
		md.AppendLine($"| Out parameters initialized | {shells.OutParametersInitialized} |");
		md.AppendLine($"| Ref returns stubbed | {shells.RefReturnsStubbed} |");
		md.AppendLine($"| Compiler-generated types removed | {shells.CompilerGeneratedTypesRemoved} |");
		md.AppendLine($"| Unity callbacks kept | {shells.UnityCallbacksKept} |");
		md.AppendLine($"| UnityEvent targets present | {shells.UnityEventTargets.Count(t => t.Present)}/{shells.UnityEventTargets.Count} (added: {shells.UnityEventTargets.Count(t => t.Added)}) |");
		md.AppendLine($"| AnimationEvent targets present | {shells.AnimationEventTargets.Count(t => t.Present)}/{shells.AnimationEventTargets.Count} |");
		md.AppendLine();
		foreach ((string type, string method, bool present, bool added) in shells.UnityEventTargets.Where(t => !t.Present || t.Added))
		{
			md.AppendLine($"- UnityEvent target {type}.{method}: {(added ? "added from serialized evidence" : "not found")}");
		}
		foreach ((string function, bool present) in shells.AnimationEventTargets.Where(t => !t.Present))
		{
			md.AppendLine($"- AnimationEvent function {function}: no shelled MonoBehaviour has it");
		}
		foreach (string repair in shells.Repairs.Take(MaxListedReferences))
		{
			md.AppendLine($"- Repair: {repair}");
		}
		foreach (string warning in shells.Warnings)
		{
			md.AppendLine($"- {warning}");
		}
		md.AppendLine();
	}

	private static void AppendLevel3Report(StringBuilder md, Level3RecoveryReport level3)
	{
		md.AppendLine("## Level 3 method recovery");
		md.AppendLine();
		md.AppendLine($"- Backend: {level3.Backend}, instruction set: {level3.InstructionSet}, native analysis available: {level3.NativeAnalysisAvailable}");
		if (level3.NativeAnalysisNote is not null)
		{
			md.AppendLine($"- {level3.NativeAnalysisNote}");
		}
		md.AppendLine($"- Types in game assemblies: {level3.Types}, time: {level3.AnalysisTime.TotalSeconds:0.0} s");
		md.AppendLine();
		md.AppendLine("Exact: identical to what the compiler generated (original IL, or compiler patterns rebuilt from metadata). High: translated from machine code and proven to do the same, or native code matched a verified shape. Stub: a safe default body.");
		md.AppendLine();
		md.AppendLine("| Confidence | Methods |");
		md.AppendLine("|---|---|");
		foreach ((RecoveryConfidence confidence, int count) in level3.MethodsByConfidence)
		{
			md.AppendLine($"| {confidence} | {count} |");
		}
		md.AppendLine();
		if (level3.MethodsByPattern.Count > 0)
		{
			md.AppendLine("| Recovered by | Methods |");
			md.AppendLine("|---|---|");
			foreach ((string pattern, int count) in level3.MethodsByPattern.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
			{
				md.AppendLine($"| {pattern} | {count} |");
			}
			md.AppendLine();
		}
		if (level3.StubsByReason.Count > 0)
		{
			md.AppendLine("| Stubbed because | Methods |");
			md.AppendLine("|---|---|");
			foreach ((string reason, int count) in level3.StubsByReason.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
			{
				md.AppendLine($"| {reason} | {count} |");
			}
			md.AppendLine();
		}
		AppendEngineReport(md, level3);
		md.AppendLine("Serialization check: every game MonoBehaviour is read with the recovered type, which must consume its serialized data exactly. Serialized fields are never renamed.");
		md.AppendLine();
		md.AppendLine("| Serialization | Count |");
		md.AppendLine("|---|---|");
		md.AppendLine($"| MonoBehaviours read exactly | {level3.SerializedLayoutsMatching} of {level3.SerializedLayoutsChecked} |");
		md.AppendLine($"| Script types with serialized data | {level3.SerializedTypes} |");
		md.AppendLine($"| Serialized fields expected | {level3.SerializedFieldsExpected} |");
		md.AppendLine($"| Serialized fields preserved | {level3.SerializedFieldsPreserved} |");
		md.AppendLine($"| Serialized fields in incompatible layouts | {level3.SerializedFieldsIncompatible} |");
		md.AppendLine($"| Serialized fields renamed | 0 |");
		md.AppendLine($"| Unresolved script types | {level3.UnresolvedSerializedTypes.Count} |");
		md.AppendLine();
		foreach (string unresolved in level3.UnresolvedSerializedTypes.Take(MaxListedReferences))
		{
			md.AppendLine($"- Unresolved: {unresolved}");
		}
		foreach (string mismatch in level3.SerializedLayoutMismatches.Take(MaxListedReferences))
		{
			md.AppendLine($"- Layout mismatch: {mismatch}");
		}
		if (level3.RecoveredMethods.Count > 0)
		{
			md.AppendLine();
			md.AppendLine("| Recovered method | Pattern | Confidence |");
			md.AppendLine("|---|---|---|");
			foreach ((string method, string pattern, RecoveryConfidence confidence) in level3.RecoveredMethods.Take(MaxListedReferences))
			{
				md.AppendLine($"| {method} | {pattern} | {confidence} |");
			}
		}
		md.AppendLine();
	}

	/// <summary>
	/// What the engine that proves bodies against the machine code found out about the binary, and what it refused.
	/// </summary>
	private static void AppendEngineReport(StringBuilder md, Level3RecoveryReport level3)
	{
		if (level3.EngineNote is not null)
		{
			md.AppendLine(level3.EngineNote);
			md.AppendLine();
		}
		if (!level3.EngineAvailable)
		{
			return;
		}
		if (level3.LibraryImports > 0)
		{
			md.AppendLine($"{level3.LibraryImports} methods of native libraries have their `[DllImport]` back.");
			md.AppendLine();
		}
		if (level3.BackingFields > 0)
		{
			md.AppendLine($"{level3.BackingFields} fields of auto-properties are named after their property again.");
			md.AppendLine();
		}
		md.AppendLine("| Structure of the IL2CPP runtime | Offset |");
		md.AppendLine("|---|---|");
		foreach ((string offset, string status) in level3.RuntimeOffsets)
		{
			md.AppendLine($"| {offset} | {status} |");
		}
		md.AppendLine();
		md.AppendLine("| Function of the IL2CPP runtime | Proven |");
		md.AppendLine("|---|---|");
		foreach ((string role, int count) in level3.RuntimeHelpers)
		{
			md.AppendLine($"| {role} | {count} |");
		}
		md.AppendLine();
		AppendCounts(md, "Called method identified by", "Calls", level3.CalleesByEvidence);
		AppendCounts(md, "Given up at a limit", "Methods", level3.LimitsHit);
		AppendMethods(md, "Bodies that were refused because they do not certainly do the same as the machine code. The methods have stubs.", level3.RefusedBodies);
		AppendCounts(md, "Source of iterators (coroutines)", "Methods", level3.Iterators);
		AppendMethods(md, "Iterators that are exported as the class that the compiler made of them, because `yield return` would not certainly do the same.", level3.IteratorClasses);
	}

	private static void AppendCounts(StringBuilder md, string title, string unit, Dictionary<string, int> counts)
	{
		if (counts.Count == 0)
		{
			return;
		}
		md.AppendLine($"| {title} | {unit} |");
		md.AppendLine("|---|---|");
		foreach ((string name, int count) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
		{
			md.AppendLine($"| {name} | {count} |");
		}
		md.AppendLine();
	}

	private static void AppendMethods(StringBuilder md, string title, List<(string Method, string Reason)> methods)
	{
		if (methods.Count == 0)
		{
			return;
		}
		md.AppendLine($"{title} Count: {methods.Count}.");
		md.AppendLine();
		foreach ((string method, string reason) in methods.Take(MaxListedReferences))
		{
			md.AppendLine($"- {method}: {reason}");
		}
		md.AppendLine();
	}

	private static void WriteJson(Stream stream, FullConfiguration settings, ScriptRecoveryContext context, MissingScriptScanner.ScanResult scan)
	{
		using Utf8JsonWriter json = new(stream, new JsonWriterOptions { Indented = true });
		json.WriteStartObject();
		json.WriteString("unityVersion", context.Version.ToString());
		json.WriteString("scriptContentLevel", settings.ImportSettings.ScriptContentLevel.ToString());
		json.WriteBoolean("justMakeItCompile", settings.ExportSettings.JustMakeItCompile);
		json.WriteBoolean("restorePackageScriptReferences", settings.ExportSettings.RestorePackageScriptReferences);
		if (context.ScriptLoadProblem is { } scriptLoadProblem)
		{
			json.WriteString("scriptLoadProblem", scriptLoadProblem);
		}

		json.WriteStartObject("ownership");
		foreach ((string assembly, ScriptOwnership owner) in context.Ownership.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			json.WriteString(assembly, owner.ToString());
		}
		json.WriteEndObject();

		json.WriteStartArray("packages");
		foreach (PackageDecision decision in context.PackagePlan.Decisions)
		{
			json.WriteStartObject();
			json.WriteString("name", decision.PackageName);
			json.WriteString("version", decision.Version);
			json.WriteString("evidence", decision.VersionEvidence.ToString());
			json.WriteBoolean("restored", decision.Restored);
			json.WriteBoolean("inManifest", decision.Restored && decision.InManifest);
			json.WriteNumber("scripts", decision.ScriptCount);
			json.WriteNumber("mapped", decision.MappedScriptCount);
			json.WriteNumber("unresolved", decision.UnresolvedScripts.Count);
			json.WriteString("reason", decision.Reason);
			json.WriteString("source", decision.Source);
			json.WriteStartArray("candidates");
			foreach (PackageCandidate candidate in decision.Candidates)
			{
				json.WriteStartObject();
				json.WriteString("version", candidate.Version);
				json.WriteString("source", candidate.Source);
				json.WriteNumber("mapped", candidate.Mapped);
				json.WriteNumber("missing", candidate.Missing);
				json.WriteNumber("extra", candidate.Extra);
				json.WriteEndObject();
			}
			json.WriteEndArray();
			json.WriteEndObject();
		}
		json.WriteEndArray();
		json.WriteNumber("packageResolutionMs", (long)context.PackageResolutionTime.TotalMilliseconds);

		json.WriteStartObject("references");
		json.WriteNumber("total", scan.References.Count);
		foreach (MissingScriptScanner.ReferenceKind kind in Enum.GetValues<MissingScriptScanner.ReferenceKind>())
		{
			json.WriteNumber(kind.ToString(), scan.Count(kind));
		}
		json.WriteNumber("tmp", scan.TmpReferences);
		json.WriteEndObject();

		if (context.ShellReport is { } shells)
		{
			json.WriteStartObject("justMakeItCompileReport");
			json.WriteNumber("typesKept", shells.TypesKept);
			json.WriteNumber("methodsStubbed", shells.MethodsStubbed);
			json.WriteNumber("serializedFieldsKept", shells.SerializedFieldsKept);
			json.WriteNumber("staticConstructorsRemoved", shells.StaticConstructorsRemoved);
			json.WriteNumber("postProcessorMembersRemoved", shells.PostProcessorMembersRemoved);
			json.WriteNumber("unityCallbacksKept", shells.UnityCallbacksKept);
			json.WriteNumber("unityEventTargets", shells.UnityEventTargets.Count);
			json.WriteNumber("unityEventTargetsPresent", shells.UnityEventTargets.Count(t => t.Present));
			json.WriteNumber("unityEventTargetsAdded", shells.UnityEventTargets.Count(t => t.Added));
			json.WriteNumber("animationEventTargets", shells.AnimationEventTargets.Count);
			json.WriteNumber("animationEventTargetsPresent", shells.AnimationEventTargets.Count(t => t.Present));
			json.WriteStartArray("shelledAssemblies");
			foreach (ShellGenerationReport.AssemblyEntry entry in shells.Assemblies.Where(a => a.Shelled))
			{
				json.WriteStringValue(entry.Name);
			}
			json.WriteEndArray();
			json.WriteStartArray("compiledAssemblies");
			foreach (ShellGenerationReport.AssemblyEntry entry in shells.Assemblies.Where(a => a.KeptCompiled))
			{
				json.WriteStringValue(entry.Name);
			}
			json.WriteEndArray();
			json.WriteEndObject();
		}

		if (context.Level3Report is { } level3)
		{
			json.WriteStartObject("level3Report");
			json.WriteString("backend", level3.Backend);
			json.WriteString("instructionSet", level3.InstructionSet);
			json.WriteBoolean("nativeAnalysisAvailable", level3.NativeAnalysisAvailable);
			json.WriteNumber("types", level3.Types);
			foreach ((RecoveryConfidence confidence, int count) in level3.MethodsByConfidence)
			{
				json.WriteNumber(confidence.ToString(), count);
			}
			json.WriteStartObject("patterns");
			foreach ((string pattern, int count) in level3.MethodsByPattern.OrderBy(p => p.Key, StringComparer.Ordinal))
			{
				json.WriteNumber(pattern, count);
			}
			json.WriteEndObject();
			json.WriteStartObject("stubReasons");
			foreach ((string reason, int count) in level3.StubsByReason.OrderBy(p => p.Key, StringComparer.Ordinal))
			{
				json.WriteNumber(reason, count);
			}
			json.WriteEndObject();
			WriteEngineReport(json, level3);
			json.WriteNumber("serializedLayoutsChecked", level3.SerializedLayoutsChecked);
			json.WriteNumber("serializedLayoutsMatching", level3.SerializedLayoutsMatching);
			json.WriteNumber("serializedTypes", level3.SerializedTypes);
			json.WriteNumber("serializedFieldsExpected", level3.SerializedFieldsExpected);
			json.WriteNumber("serializedFieldsPreserved", level3.SerializedFieldsPreserved);
			json.WriteNumber("serializedFieldsIncompatible", level3.SerializedFieldsIncompatible);
			json.WriteNumber("unresolvedSerializedTypes", level3.UnresolvedSerializedTypes.Count);
			json.WriteNumber("analysisMs", (long)level3.AnalysisTime.TotalMilliseconds);
			json.WriteEndObject();
		}

		json.WriteNumber("decompilerErrorCount", context.DecompilerErrors.Count);
		json.WriteStartArray("decompilerErrors");
		foreach (string error in context.DecompilerErrors.Order(StringComparer.Ordinal).Take(MaxListedReferences))
		{
			json.WriteStringValue(error);
		}
		json.WriteEndArray();
		if (context.PackagePlanError is { } planError)
		{
			json.WriteString("packagePlanError", planError);
		}
		json.WriteEndObject();
	}

	private static void WriteEngineReport(Utf8JsonWriter json, Level3RecoveryReport level3)
	{
		json.WriteBoolean("engineAvailable", level3.EngineAvailable);
		if (level3.EngineNote is not null)
		{
			json.WriteString("engineNote", level3.EngineNote);
		}
		json.WriteNumber("libraryImports", level3.LibraryImports);
		json.WriteNumber("backingFields", level3.BackingFields);
		json.WriteStartObject("runtimeOffsets");
		foreach ((string offset, string status) in level3.RuntimeOffsets)
		{
			json.WriteString(offset, status);
		}
		json.WriteEndObject();
		WriteCounts(json, "runtimeFunctions", level3.RuntimeHelpers.ToDictionary(h => h.Role, h => h.Count));
		WriteCounts(json, "calleesByEvidence", level3.CalleesByEvidence);
		WriteCounts(json, "limitsHit", level3.LimitsHit);
		WriteMethods(json, "refusedBodies", level3.RefusedBodies);
		WriteCounts(json, "iterators", level3.Iterators);
		WriteMethods(json, "iteratorClasses", level3.IteratorClasses);
	}

	private static void WriteCounts(Utf8JsonWriter json, string name, Dictionary<string, int> counts)
	{
		json.WriteStartObject(name);
		foreach ((string key, int count) in counts.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			json.WriteNumber(key, count);
		}
		json.WriteEndObject();
	}

	/// <summary>
	/// Writes the number of methods and the first ones.
	/// </summary>
	private static void WriteMethods(Utf8JsonWriter json, string name, List<(string Method, string Reason)> methods)
	{
		json.WriteNumber($"{name}Count", methods.Count);
		json.WriteStartArray(name);
		foreach ((string method, string reason) in methods.Take(MaxListedReferences))
		{
			json.WriteStartObject();
			json.WriteString("method", method);
			json.WriteString("reason", reason);
			json.WriteEndObject();
		}
		json.WriteEndArray();
	}
}
