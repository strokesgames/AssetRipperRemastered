using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.PrimaryContent.Scripts;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using ScriptExportCollection = AssetRipper.Export.PrimaryContent.Scripts.ScriptExportCollection;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// A damaged library costs its own scripts, but not the ones that use it.
/// </summary>
/// <remarks>
/// Flipped bits in the metadata of UnityEngine.UI.dll were not noticed while the game was loaded. When its file was written again, that failed,
/// and all scripts of Assembly-CSharp were missing in the export.
/// </remarks>
internal class UnreadableReferenceTests
{
	private const string Report = "Assembly 'Damaged' could not be read while other scripts were decompiled: Simulated failure. Scripts that use it may be incomplete.";

	[Test]
	public async Task ScriptThatUsesADamagedLibraryIsInTheProject()
	{
		BaseManager manager = CreateManager();
		SkipReport report = new(LogCategory.Export);
		ScriptDecompiler decompiler = new(manager);
		decompiler.Skipped = report;
		VirtualFileSystem fileSystem = new();

		foreach (string name in (string[])["First", "Second"])
		{
			decompiler.DecompileWholeProject(manager.GetAssemblies().Single(assembly => assembly.Name == name), $"/output/{name}", fileSystem);
		}

		using (Assert.Multiple())
		{
			await Assert.That(ReadScript(fileSystem, "First")).Contains("public Widget widget;");
			await Assert.That(ReadScript(fileSystem, "Second")).Contains("public Widget widget;");
			await Assert.That(GetItems(report)).IsEqualTo(Report).Because("the library is reported once, not for every assembly that uses it");
		}
	}

	[Test]
	public async Task ScriptThatUsesADamagedLibraryIsInThePrimaryContent()
	{
		SkipReport report = new(LogCategory.Export);
		ScriptExportCollection collection = new(new ScriptContentExtractor(CreateManager()), report);
		VirtualFileSystem fileSystem = new();

		collection.Export("/output", fileSystem);

		using (Assert.Multiple())
		{
			await Assert.That(ReadScript(fileSystem, "First")).Contains("public Widget widget;");
			await Assert.That(ReadScript(fileSystem, "Second")).Contains("public Widget widget;");
			await Assert.That(GetItems(report)).Contains(Report);
			await Assert.That(GetItems(report)).DoesNotContain("Assembly 'First'");
			await Assert.That(GetItems(report)).DoesNotContain("Assembly 'Second'");
		}
	}

	/// <summary>
	/// It is not a reference then, but what was asked for.
	/// </summary>
	[Test]
	public async Task DamagedLibraryItselfIsStillReportedAsNotDecompiled()
	{
		BaseManager manager = CreateManager();
		SkipReport report = new(LogCategory.Export);
		ScriptDecompiler decompiler = new(manager);
		decompiler.Skipped = report;

		decompiler.DecompileWholeProject(manager.GetAssemblies().Single(assembly => assembly.Name == "Damaged"), "/output", new VirtualFileSystem());

		await Assert.That(GetItems(report)).StartsWith("Assembly 'Damaged' could not be decompiled completely: Simulated failure.");
	}

	[Test]
	public async Task FullMemoryIsNotTakenForADamagedLibrary()
	{
		BaseManager manager = CreateManager(new OutOfMemoryException());
		ScriptDecompiler decompiler = new(manager);
		decompiler.Skipped = new SkipReport(LogCategory.Export);

		await Assert.That(() => decompiler.DecompileWholeProject(manager.GetAssemblies().Single(assembly => assembly.Name == "First"), "/output", new VirtualFileSystem())).Throws<OutOfMemoryException>();
	}

	/// <summary>
	/// The decompiler reads the references of an assembly on several threads. This failed with "An item with the same key has already been added".
	/// </summary>
	[Test]
	public async Task ThreadsThatAskForTheSameAssemblyGetTheSameFile()
	{
		BaseManager manager = new(_ => { });
		int[] numbers = Enumerable.Range(0, 50).ToArray();
		AssemblyDefinition[] assemblies = numbers.Select(number => AddAssembly(manager, $"Library{number}")).ToArray();
		const int ThreadCount = 4;
		Stream[][] results = new Stream[ThreadCount][];
		using Barrier barrier = new(ThreadCount);

		await Task.WhenAll(Enumerable.Range(0, ThreadCount).Select(index => Task.Factory.StartNew(() =>
		{
			barrier.SignalAndWait();
			results[index] = assemblies.Select(manager.GetStreamForAssembly).ToArray();
		}, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

		await Assert.That(numbers.All(number => results.All(streams => ReferenceEquals(streams[number], results[0][number])))).IsTrue();
	}

	/// <summary>
	/// Creates two assemblies with a script that has a field of a type from a damaged one.
	/// </summary>
	private static BaseManager CreateManager(Exception? exception = null)
	{
		BaseManager manager = new DamagedLibraryManager(exception ?? new InvalidOperationException("Simulated failure."));
		AddAssembly(manager, "mscorlib");
		ModuleDefinition damaged = AddAssembly(manager, "Damaged").ManifestModule!;
		TypeDefinition widget = new("Library", "Widget", TypeAttributes.Public, damaged.CorLibTypeFactory.Object.Type);
		damaged.TopLevelTypes.Add(widget);
		foreach (string name in (string[])["First", "Second"])
		{
			ModuleDefinition module = AddAssembly(manager, name).ManifestModule!;
			TypeDefinition script = new("Game", "Screen", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type);
			script.Fields.Add(new FieldDefinition("widget", FieldAttributes.Public, module.DefaultImporter.ImportType(widget).ToTypeSignature(false)));
			module.TopLevelTypes.Add(script);
		}
		return manager;
	}

	private static AssemblyDefinition AddAssembly(BaseManager manager, string name)
	{
		AssemblyDefinition assembly = new(name, new Version(4, 0, 0, 0));
		assembly.Modules.Add(new ModuleDefinition(name + ".dll", KnownCorLibs.MsCorLib_v4_0_0_0));
		manager.Add(assembly);
		return assembly;
	}

	private static string ReadScript(VirtualFileSystem fileSystem, string assembly)
	{
		string? path = fileSystem.Directory.EnumerateFiles("/output", "*", SearchOption.AllDirectories).SingleOrDefault(file => file.Contains($"/{assembly}/", StringComparison.Ordinal) && file.EndsWith("/Screen.cs", StringComparison.Ordinal));
		return path is null ? "" : fileSystem.File.ReadAllText(path);
	}

	private static string GetItems(SkipReport report) => string.Join('|', report.GetItems().Select(item => item.ToString()));

	private sealed class DamagedLibraryManager(Exception exception) : BaseManager(_ => { }), IAssemblyManager
	{
		Stream IAssemblyManager.GetStreamForAssembly(AssemblyDefinition assembly)
		{
			return assembly.Name == "Damaged" ? throw exception : GetStreamForAssembly(assembly);
		}
	}
}
