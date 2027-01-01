using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.PrimaryContent.Scripts;
using AssetRipper.Export.Tests.Unity7;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;
using AssetRipper.IO.Files;
using AssetRipper.Processing;
using ICSharpCode.Decompiler.CSharp;
using ScriptExportCollection = AssetRipper.Export.PrimaryContent.Scripts.ScriptExportCollection;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// What ends an export also ends it while scripts are decompiled. The decompiler does not throw the exception of a file, but records it.
/// </summary>
internal class FullDiskTests
{
	private const int WindowsDiskFull = unchecked((int)0x80070070);

	[Test]
	[Arguments("disk")]
	[Arguments("memory")]
	[Arguments("cancel")]
	public async Task ProjectExportEndsWhenAScriptCannotBeWritten(string reason)
	{
		GameData gameData = CreateGame();
		AssemblyDefinition assembly = gameData.AssemblyManager.GetAssemblies().Single(assembly => assembly.Name == "Assembly-CSharp");
		SkipReport report = new(LogCategory.Export);
		ScriptDecompiler decompiler = new(gameData.AssemblyManager);
		decompiler.Skipped = report;
		FailingFileSystem fileSystem = CreateFullDisk(CreateException(reason));

		Exception? exception = await Assert.That(() => decompiler.DecompileWholeProject(assembly, "/scripts", fileSystem)).Throws<Exception>();

		using (Assert.Multiple())
		{
			await Assert.That(ExportFailure.IsLimitedToOneCollection(exception!)).IsFalse();
			await Assert.That(report.Count).IsEqualTo(0);
		}
	}

	[Test]
	[Arguments("disk")]
	[Arguments("memory")]
	[Arguments("cancel")]
	public async Task PrimaryContentExportEndsWhenAScriptCannotBeWritten(string reason)
	{
		SkipReport report = new(LogCategory.Export);
		ScriptExportCollection collection = CreatePrimaryContentScripts(CreateGame(), report);

		Exception? exception = await Assert.That(() => collection.Export("/scripts", CreateFullDisk(CreateException(reason)))).Throws<Exception>();

		using (Assert.Multiple())
		{
			await Assert.That(ExportFailure.IsLimitedToOneCollection(exception!)).IsFalse();
			await Assert.That(report.Count).IsEqualTo(0);
		}
	}

	/// <summary>
	/// A path that is too long, for example, concerns only the one script. The assembly is reported once.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ExportGoesOnWhenOnlyTheScriptIsTheProblem(bool primaryContent)
	{
		GameData gameData = CreateGame();
		SkipReport report = new(LogCategory.Export);
		FailingFileSystem fileSystem = CreateFullDisk(new PathTooLongException("Simulated failure."));

		if (primaryContent)
		{
			CreatePrimaryContentScripts(gameData, report).Export("/scripts", fileSystem);
		}
		else
		{
			ScriptDecompiler decompiler = new(gameData.AssemblyManager);
			decompiler.Skipped = report;
			decompiler.DecompileWholeProject(gameData.AssemblyManager.GetAssemblies().Single(assembly => assembly.Name == "Assembly-CSharp"), "/scripts", fileSystem);
		}

		await Assert.That(report.GetItems().Single(item => item.Name == "Assembly 'Assembly-CSharp'").ToString())
			.StartsWith("Assembly 'Assembly-CSharp' could not be decompiled completely: There are ").And.EndsWith(": Simulated failure. Some or all of its scripts are missing or incomplete in the export.");
	}

	private static Exception CreateException(string reason) => reason switch
	{
		"disk" => new IOException("Simulated full disk.", WindowsDiskFull),
		"memory" => new OutOfMemoryException(),
		_ => new OperationCanceledException(),
	};

	private static ScriptExportCollection CreatePrimaryContentScripts(GameData gameData, SkipReport report)
	{
		return new ScriptExportCollection(new ScriptContentExtractor(gameData.AssemblyManager, LanguageVersion.Latest), report);
	}

	private static GameData CreateGame()
	{
		VirtualFileSystem player = CoreClrTestPlayer.CreateMonoPlayer();
		CoreClrTestPlayer.WriteFile(player, $"{CoreClrTestPlayer.DataManagedFolder}/Assembly-CSharp.dll", CoreClrTestPlayer.GameAssembly());
		SyntheticGame.AddFile(player, "level0", SyntheticGame.CreateTextFile(["Text"]));
		return new ExportHandler(new FullConfiguration()).LoadAndProcess([CoreClrTestPlayer.Root], player);
	}

	/// <summary>
	/// Creates a file system in which scripts cannot be written.
	/// </summary>
	private static FailingFileSystem CreateFullDisk(Exception exception)
	{
		VirtualFileSystem files = new();
		files.Directory.Create("/scripts");
		return new FailingFileSystem(files, create: path =>
		{
			if (path.EndsWith(".cs", StringComparison.Ordinal))
			{
				throw exception;
			}
		});
	}
}
