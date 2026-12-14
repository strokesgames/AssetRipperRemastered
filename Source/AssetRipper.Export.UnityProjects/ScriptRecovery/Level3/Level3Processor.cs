using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Processing;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Completes the Level 3 report after loading: how method bodies were recovered, and whether the recovered types
/// read every serialized MonoBehaviour exactly.
/// </summary>
/// <remarks>
/// A MonoBehaviour's data only loads when the type's serialized layout consumes exactly its bytes,
/// so a successful load proves that the recovered fields match what the game serialized.
/// </remarks>
public sealed class Level3Processor(FullConfiguration settings) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		ScriptRecoveryContext context = ScriptRecoveryContext.Get(gameData, settings);
		List<AssemblyDefinition> assemblies = gameData.AssemblyManager.IsSet ? gameData.AssemblyManager.GetAssemblies().ToList() : [];
		Level3RecoveryReport report = Level3OutputFormat.GetReport(assemblies) ?? CreateReport(gameData, assemblies);
		ValidateSerializedLayouts(gameData, context, report);
		report.Sort();
		context.Level3Report = report;
		Logger.Info(LogCategory.Processing, $"Level 3: {report.SerializedLayoutsMatching} of {report.SerializedLayoutsChecked} game MonoBehaviours match their recovered layout");
	}

	private static Level3RecoveryReport CreateReport(GameData gameData, List<AssemblyDefinition> assemblies)
	{
		Level3RecoveryReport report = new()
		{
			Backend = gameData.AssemblyManager.ScriptingBackend.ToString(),
			InstructionSet = "-",
			NativeAnalysisAvailable = false,
		};
		ScriptingBackend backend = gameData.AssemblyManager.ScriptingBackend;
		if (backend.HasOriginalIL())
		{
			report.NativeAnalysisNote = $"{backend} games contain their original IL, so every method body is exact.";
			foreach (AssemblyDefinition assembly in assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)))
			{
				foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.GetAllTypes()))
				{
					report.Types++;
					foreach (MethodDefinition method in type.Methods)
					{
						if (method.CilMethodBody is not null)
						{
							report.Recovered(Level3OutputFormat.Describe(method), "original IL", RecoveryConfidence.Exact);
						}
					}
				}
			}
		}
		else
		{
			report.NativeAnalysisNote = "Method bodies were built by another recovery format.";
		}
		return report;
	}

	private static void ValidateSerializedLayouts(GameData gameData, ScriptRecoveryContext context, Level3RecoveryReport report)
	{
		if (!gameData.AssemblyManager.IsSet)
		{
			return;
		}
		HashSet<string> mismatched = new(StringComparer.Ordinal);
		Dictionary<string, int?> fieldsByScript = new(StringComparer.Ordinal);
		foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
		{
			if (asset is not IMonoBehaviour behaviour || behaviour.ScriptP is not IMonoScript script)
			{
				continue;
			}
			if (context.GetOwnership(script.GetAssemblyNameFixed()) != ScriptOwnership.GameSource)
			{
				continue;
			}
			if (behaviour.Structure is not (UnloadedStructure or SerializableStructure))
			{
				continue;
			}
			string name = script.GetFullName();
			if (!fieldsByScript.ContainsKey(name))
			{
				SerializableType? type = script.GetBehaviourType(gameData.AssemblyManager, out string? failure);
				fieldsByScript.Add(name, type?.Fields.Count);
				if (type is null)
				{
					report.UnresolvedSerializedTypes.Add($"{name}: {failure ?? "not found"}");
				}
			}
			report.SerializedLayoutsChecked++;
			if (behaviour.LoadStructure() is not null)
			{
				report.SerializedLayoutsMatching++;
			}
			else if (mismatched.Add(name))
			{
				report.SerializedLayoutMismatches.Add(name);
			}
		}
		foreach ((string name, int? fields) in fieldsByScript)
		{
			if (fields is not { } count)
			{
				continue;
			}
			report.SerializedTypes++;
			report.SerializedFieldsExpected += count;
			if (mismatched.Contains(name))
			{
				report.SerializedFieldsIncompatible += count;
			}
			else
			{
				report.SerializedFieldsPreserved += count;
			}
		}
	}
}
