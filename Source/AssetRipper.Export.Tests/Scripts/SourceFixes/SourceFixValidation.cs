using AsmResolver.DotNet;
using AssetRipper.Assets;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using AssetRipper.Processing.Assemblies;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_6;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Exports the scripts of a real game at content level 3 and checks that the fixes for the source only change names and access.
/// </summary>
/// <remarks>
/// The whole game is loaded, because a name that an asset has as text must stay, but only the scripts and the settings are exported.
/// </remarks>
internal class SourceFixValidation
{
	private const string InputVariable = "ASSETRIPPER_REPAIR_INPUT";
	private const string OutputVariable = "ASSETRIPPER_REPAIR_OUTPUT";
	/// <summary>
	/// If it has any value, the fixes are left out, so that two exports can be compared.
	/// </summary>
	private const string WithoutFixesVariable = "ASSETRIPPER_REPAIR_WITHOUT_FIXES";
	private const string Requirements = $"Needs a game in {InputVariable} and a folder that is empty or missing in {OutputVariable}.";

	[Test]
	[Explicit]
	public async Task FixesDoNotTouchTheCode()
	{
		string? input = Environment.GetEnvironmentVariable(InputVariable);
		string? output = Environment.GetEnvironmentVariable(OutputVariable);
		Skip.Unless(!string.IsNullOrEmpty(input), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(output), Requirements);

		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = ScriptContentLevel.Level3;
		settings.ImportSettings.StreamingAssetsMode = StreamingAssetsMode.Ignore;
		settings.ExportSettings.ScriptExportMode = ScriptExportMode.Decompiled;
		List<string> problems = [];
		ScriptHandler handler = new(settings, problems, !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(WithoutFixesVariable)));
		GameData game = handler.LoadAndProcess([input!], LocalFileSystem.Instance);
		handler.Export(game, output!, LocalFileSystem.Instance);

		int references = 0;
		List<string> unresolved = FindUnresolved(Path.Combine(output!, "AuxiliaryFiles", "GameAssemblies"), ref references);
		TestContext.Current?.Output.WriteLine($"{references} references to members of the game, {unresolved.Count} find nothing, {Environment.WorkingSet / (1 << 20)} MB");
		foreach (string reference in unresolved.Take(50))
		{
			TestContext.Current?.Output.WriteLine($"  {reference}");
		}
		await Assert.That(string.Join('\n', problems)).IsEmpty();
	}

	/// <summary>
	/// Finds the references to types and members of the exported assemblies that do not exist.
	/// </summary>
	private static List<string> FindUnresolved(string folder, ref int count)
	{
		List<string> unresolved = [];
		RuntimeContext context = new(DotNetRuntimeInfo.NetFramework(4, 0), (bool?)null, null, null, [folder]);
		List<AssemblyDefinition> assemblies = [.. Directory.EnumerateFiles(folder, "*.dll").Order(StringComparer.Ordinal).Select(context.LoadAssembly)];
		foreach (ModuleDefinition module in assemblies.SelectMany(a => a.Modules))
		{
			foreach (TypeReference reference in module.GetImportedTypeReferences())
			{
				Check(module, reference, reference.Scope?.GetAssembly()?.Name, ref count);
			}
			foreach (MemberReference reference in module.GetImportedMemberReferences())
			{
				Check(module, reference, reference.DeclaringType?.Scope?.GetAssembly()?.Name, ref count);
			}
		}
		return unresolved;

		void Check(ModuleDefinition module, IMemberDescriptor reference, string? assembly, ref int total)
		{
			if (assembly is not null && assemblies.Any(a => a.Name == assembly))
			{
				total++;
				if (reference.Resolve(context, out _) != ResolutionStatus.Success)
				{
					unresolved.Add($"{module.Name}: {reference.FullName}");
				}
			}
		}
	}

	/// <summary>
	/// Compares the code before and after each fix, and leaves everything out that has nothing to do with scripts.
	/// </summary>
	private sealed class ScriptHandler(FullConfiguration settings, List<string> problems, bool withoutFixes) : ExportHandler(settings)
	{
		protected override IEnumerable<IAssetProcessor> GetProcessors()
		{
			foreach (IAssetProcessor processor in base.GetProcessors())
			{
				if (processor is GenericTypeNameProcessor or AccessorNameProcessor or AttributePropertyProcessor or PointerStubProcessor or SameSignatureProcessor or NestedTypeAccessProcessor)
				{
					if (!withoutFixes)
					{
						yield return new WatchedProcessor(processor, problems);
					}
				}
				else if (processor.GetType().Namespace is { } name && (name.EndsWith(".Assemblies", StringComparison.Ordinal) || name.Contains(".ScriptRecovery", StringComparison.Ordinal)))
				{
					yield return processor;
				}
			}
		}

		protected override void BeforeExport(ProjectExporter projectExporter)
		{
			projectExporter.OverrideExporter<IUnityObjectBase>(new RestExporter(), true);
		}
	}

	private sealed class WatchedProcessor(IAssetProcessor processor, List<string> problems) : IAssetProcessor
	{
		public void Process(GameData gameData)
		{
			Dictionary<MethodDefinition, string> before = GetCode(gameData.AssemblyManager);
			Dictionary<IMemberDefinition, string> namesBefore = GetDeclarations(gameData.AssemblyManager);
			long start = Stopwatch.GetTimestamp();
			processor.Process(gameData);
			TimeSpan time = Stopwatch.GetElapsedTime(start);
			Dictionary<MethodDefinition, string> after = GetCode(gameData.AssemblyManager);

			List<string> changed = [.. before.Where(pair => after.GetValueOrDefault(pair.Key) != pair.Value).Select(pair => pair.Key.FullName)];
			int renamed = GetDeclarations(gameData.AssemblyManager).Count(pair => namesBefore.TryGetValue(pair.Key, out string? declaration) && declaration != pair.Value);
			TestContext.Current?.Output.WriteLine($"{processor.GetType().Name}: {time.TotalSeconds:F1} s, {before.Count} methods, {after.Count - before.Count} new ones, {changed.Count} with other operations, {renamed} types and members with another name or access");
			if (processor is not PointerStubProcessor)
			{
				problems.AddRange(changed.Select(name => $"{processor.GetType().Name} changed {name}"));
			}
		}

		private static Dictionary<IMemberDefinition, string> GetDeclarations(IAssemblyManager manager)
		{
			return manager.GetAssemblies()
				.SelectMany(a => a.Modules)
				.SelectMany(m => m.GetAllTypes())
				.SelectMany(t => t.Methods.Concat<IMemberDefinition>(t.Fields).Concat(t.Properties).Concat(t.Events).Append(t))
				.ToDictionary(m => m, m => m is TypeDefinition type ? $"{type.Name} {type.Attributes}" : m.Name ?? "");
		}

		private static Dictionary<MethodDefinition, string> GetCode(IAssemblyManager manager)
		{
			return manager.GetAssemblies()
				.SelectMany(a => a.Modules)
				.SelectMany(m => m.GetAllTypes())
				.SelectMany(t => t.Methods)
				.ToDictionary(m => m, m => string.Concat(m.CilMethodBody?.Instructions.Select(i => (char)i.OpCode.Code) ?? []));
		}
	}

	/// <summary>
	/// Leaves out everything except the scripts and the settings of the project.
	/// </summary>
	private sealed class RestExporter : IAssetExporter
	{
		private readonly DummyAssetExporter exporter = DummyAssetExporter.Get(false, false);

		public bool TryCreateCollection(IUnityObjectBase asset, [NotNullWhen(true)] out IExportCollection? exportCollection)
		{
			exportCollection = null;
			return asset is not (IMonoScript or IGlobalGameManager) && exporter.TryCreateCollection(asset, out exportCollection);
		}

		public AssetType ToExportType(IUnityObjectBase asset)
		{
			return exporter.ToExportType(asset);
		}

		public bool ToUnknownExportType(Type type, out AssetType assetType)
		{
			return exporter.ToUnknownExportType(type, out assetType);
		}
	}
}
