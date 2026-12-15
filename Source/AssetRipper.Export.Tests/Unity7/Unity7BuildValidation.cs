using AsmResolver.DotNet;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;

namespace AssetRipper.Export.Tests.Unity7;

/// <summary>
/// Loads a real Unity 7 CoreCLR player.
/// </summary>
internal class Unity7BuildValidation
{
	private const string Requirements = "Needs a Unity 7 CoreCLR player. Set ASSETRIPPER_UNITY7_BUILD to the folder that holds its executable.";

	[Test]
	[Explicit]
	public async Task EverySerializedFileParsesAndTheGameAssembliesLoad()
	{
		string? build = Environment.GetEnvironmentVariable("ASSETRIPPER_UNITY7_BUILD");
		Skip.Unless(!string.IsNullOrEmpty(build), Requirements);

		List<string> serializedFiles = Directory.EnumerateFiles(build!, "*", SearchOption.AllDirectories)
			.Where(path => SerializedFile.IsSerializedFile(path, LocalFileSystem.Instance))
			.ToList();
		List<string> problems = [];
		foreach (string path in serializedFiles)
		{
			try
			{
				SerializedFile file = SerializedFile.FromFile(path, LocalFileSystem.Instance);
				if (file.DataComponents.IsUnparsed)
				{
					problems.Add($"{path}: {file.DataComponents.Describe(file.Generation)}");
				}
			}
			catch (Exception ex)
			{
				problems.Add($"{path}: {ex.GetType().Name}: {ex.Message}");
			}
		}

		using GameStructure structure = GameStructure.Load([build!], LocalFileSystem.Instance, new CoreConfiguration());
		IAssemblyManager manager = structure.AssemblyManager;
		TypeDefinition? behaviour = manager.GetAssemblies()
			.FirstOrDefault(a => a.Name == "Assembly-CSharp")?
			.ManifestModule?.TopLevelTypes
			.FirstOrDefault(t => t.BaseType?.Name == "MonoBehaviour");
		TypeDefinition? root = behaviour;
		while (root?.BaseType is { } baseType)
		{
			root = baseType.Resolve(manager.RuntimeContext);
		}

		List<IMonoBehaviour> gameBehaviours = structure.FileCollection.FetchAssets()
			.OfType<IMonoBehaviour>()
			.Where(b => b.ScriptP is IMonoScript script && script.GetAssemblyNameFixed() == "Assembly-CSharp")
			.ToList();
		int unloadedBehaviours = gameBehaviours.Count(b => b.LoadStructure() is null);

		using (Assert.Multiple())
		{
			await Assert.That(serializedFiles.Count).IsGreaterThan(0);
			await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
			await Assert.That(structure.IsValid).IsTrue();
			await Assert.That(structure.FileCollection.FailedFiles.Count).IsEqualTo(0);
			await Assert.That(structure.PlatformStructure?.Backend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(manager.ScriptingBackend).IsEqualTo(ScriptingBackend.CoreClr);
			await Assert.That(manager.IsAssemblyLoaded("Assembly-CSharp")).IsTrue();
			await Assert.That(manager.Mscorlib?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName);
			await Assert.That(behaviour).IsNotNull();
			await Assert.That(root?.FullName).IsEqualTo("System.Object");
			await Assert.That(root?.DeclaringModule?.Assembly?.Name?.Value).IsEqualTo(CoreLibrary.PrivateCoreLibName)
				.Because("System.Object must resolve through the System.Runtime facade into the real core library");
			await Assert.That(gameBehaviours.Count).IsGreaterThan(0);
			await Assert.That(unloadedBehaviours).IsEqualTo(0).Because("every MonoBehaviour of the game must match the layout of its script");
		}
	}
}
