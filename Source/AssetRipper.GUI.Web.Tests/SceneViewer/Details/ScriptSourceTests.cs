using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.GUI.Web.Tests.SceneViewer.Details;

/// <summary>
/// The C# of one script, also while an export uses the same assemblies.
/// </summary>
internal class ScriptSourceTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

	/// <summary>
	/// After loading, the assemblies are only written when somebody asks for one.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ClassIsShownAsCSharp(bool isWritten)
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		if (!isWritten)
		{
			manager.ClearStreamCache();
		}

		ScriptSourceResult result = Create(manager).Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(ScriptSourceState.Found).Because(result.Text);
			await Assert.That(result.Text).Contains("namespace Shops").And.Contains("public class HatShop : MonoBehaviour").And.Contains("public float price;").And.Contains("return 42;");
			await Assert.That(result.Text).DoesNotContain("\r").Because("the browser counts the lines");
			await Assert.That(result.Text).DoesNotStartWith("//").Because("the methods are all there");
		}
	}

	[Test]
	public async Task NestedClassIsShownWithTheClassAroundIt()
	{
		ViewerTestGame game = new();

		ScriptSourceResult result = Create(ScriptTestGame.CreateManager()).Get(ScriptTestGame.AddScript(game, "Shops", "HatShop/Shelf"));

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(ScriptSourceState.Found).Because(result.Text);
			await Assert.That(result.Text).Contains("public class HatShop").And.Contains("public class Shelf").And.Contains("public int width;");
		}
	}

	[Test]
	[Arguments("Shops", "BookShop", ScriptTestGame.GameAssembly, "The class Shops.BookShop is not in Assembly-CSharp.")]
	[Arguments("", "HatShop", ScriptTestGame.GameAssembly, "The class HatShop is not in Assembly-CSharp.")]
	[Arguments("Shops", "HatShop", "Missing", "The class Shops.HatShop is not in Missing.")]
	[Arguments("", "", ScriptTestGame.GameAssembly, "The class  is not in Assembly-CSharp.")]
	public async Task MissingClassIsASentence(string @namespace, string name, string assembly, string expected)
	{
		ViewerTestGame game = new();

		ScriptSourceResult result = Create(ScriptTestGame.CreateManager()).Get(ScriptTestGame.AddScript(game, @namespace, name, assembly));

		await Assert.That(result).IsEqualTo(new ScriptSourceResult(ScriptSourceState.Failed, expected));
	}

	[Test]
	public async Task GameWithoutScriptsIsASentence()
	{
		ViewerTestGame game = new();

		ScriptSourceResult result = Create(game.GameData.AssemblyManager).Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));

		await Assert.That(result).IsEqualTo(new ScriptSourceResult(ScriptSourceState.Failed, "The scripts of this game are not loaded."));
	}

	[Test]
	[Arguments(ScriptingBackend.IL2Cpp, ScriptContentLevel.Level2, "// This game has native code, so the methods are empty or return a default value.\n")]
	[Arguments(ScriptingBackend.IL2Cpp, ScriptContentLevel.Level3, "// This game has native code. Methods that could not be recovered from it are empty or return a default value.\n")]
	[Arguments(ScriptingBackend.Mono, ScriptContentLevel.Level1, "// The methods are empty or return a default value because of the script content level in the settings.\n")]
	[Arguments(ScriptingBackend.Mono, ScriptContentLevel.Level3, "")]
	public async Task CodeSaysWhenItsMethodsAreEmpty(ScriptingBackend backend, ScriptContentLevel level, string expected)
	{
		ViewerTestGame game = new();
		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = level;
		ScriptSource source = new(ScriptTestGame.CreateManager(backend), settings, new ExportJobRunner().TryRunWhileIdle);

		ScriptSourceResult result = source.Get(ScriptTestGame.AddScript(game, "", "Tool", ScriptTestGame.OtherAssembly));

		await Assert.That(result.Text).StartsWith($"{expected}public class Tool");
	}

	/// <summary>
	/// The decompiler writes a changed sign as a subtraction, which gives another zero. An export corrects that in recovered methods.
	/// </summary>
	[Test]
	[Arguments(ScriptingBackend.IL2Cpp, ScriptContentLevel.Level3, "return -price;")]
	[Arguments(ScriptingBackend.IL2Cpp, ScriptContentLevel.Level2, "return 0f - price;")]
	[Arguments(ScriptingBackend.Mono, ScriptContentLevel.Level3, "return 0f - price;")]
	public async Task RecoveredCodeLooksLikeInAnExport(ScriptingBackend backend, ScriptContentLevel level, string expected)
	{
		ViewerTestGame game = new();
		FullConfiguration settings = new();
		settings.ImportSettings.ScriptContentLevel = level;
		ScriptSource source = new(ScriptTestGame.CreateManager(backend), settings, new ExportJobRunner().TryRunWhileIdle);

		ScriptSourceResult result = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));

		await Assert.That(result.Text).Contains(expected);
	}

	/// <summary>
	/// The decompiler gives up when a reference cannot be read. An export leaves a damaged library out, so the viewer does it, too.
	/// </summary>
	[Test]
	public async Task DamagedLibraryOnlyCostsItsOwnClasses()
	{
		ViewerTestGame game = new();
		ScriptSource source = Create(ScriptTestGame.CreateManager(damaged: "mscorlib"));

		ScriptSourceResult first = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));
		ScriptSourceResult other = source.Get(ScriptTestGame.AddScript(game, "", "Tool", ScriptTestGame.OtherAssembly));

		using (Assert.Multiple())
		{
			await Assert.That(first.State).IsEqualTo(ScriptSourceState.Found).Because(first.Text);
			await Assert.That(first.Text).Contains("public class HatShop : MonoBehaviour").And.Contains("public float price;");
			await Assert.That(other.State).IsEqualTo(ScriptSourceState.Found).Because(other.Text);
		}
	}

	[Test]
	public async Task ClassOfADamagedLibraryIsASentence()
	{
		ViewerTestGame game = new();

		ScriptSourceResult result = Create(ScriptTestGame.CreateManager(damaged: ScriptTestGame.OtherAssembly)).Get(ScriptTestGame.AddScript(game, "", "Tool", ScriptTestGame.OtherAssembly));

		await Assert.That(result).IsEqualTo(new ScriptSourceResult(ScriptSourceState.Failed, "The code of Tool could not be made: Simulated damage."));
	}

	/// <summary>
	/// An export and the viewer would move the same position in the shared stream, and both would read wrong bytes.
	/// </summary>
	[Test]
	public async Task SharedStreamIsLeftAlone()
	{
		ViewerTestGame game = new();
		BaseManager manager = ScriptTestGame.CreateManager();
		// The stream that an assembly came from is still used for its classes. The processors of a game drop it, too.
		manager.ClearStreamCache();
		AssemblyDefinition assembly = manager.GetAssemblies().Single(assembly => assembly.Name == ScriptTestGame.GameAssembly);
		Stream shared = manager.GetStreamForAssembly(assembly);
		byte[] before = ReadAll(shared);
		shared.Position = 123;

		ScriptSourceResult result = Create(manager).Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(ScriptSourceState.Found).Because(result.Text);
			await Assert.That(shared.Position).IsEqualTo(123);
			await Assert.That(ReferenceEquals(manager.GetStreamForAssembly(assembly), shared)).IsTrue();
			await Assert.That(ReadAll(shared).AsSpan().SequenceEqual(before)).IsTrue();
		}
	}

	[Test]
	public async Task ExportGoesFirstAndWhatIsThereStaysThere()
	{
		ViewerTestGame game = new();
		ExportJobRunner exports = new();
		ScriptSource source = new(ScriptTestGame.CreateManager(), new FullConfiguration(), exports.TryRunWhileIdle);
		using ManualResetEventSlim isRunning = new();
		using ManualResetEventSlim canFinish = new();

		ScriptSourceResult before = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));
		Task<ExportJobStatus> export = exports.RunUnstagedAsync("nowhere", _ =>
		{
			isRunning.Set();
			canFinish.Wait(Timeout);
		});
		isRunning.Wait(Timeout);
		ScriptSourceResult sameAssembly = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop/Shelf"));
		ScriptSourceResult otherAssembly = source.Get(ScriptTestGame.AddScript(game, "", "Tool", ScriptTestGame.OtherAssembly));
		canFinish.Set();
		await export.WaitAsync(Timeout);
		ScriptSourceResult after = source.Get(ScriptTestGame.AddScript(game, "", "Tool", ScriptTestGame.OtherAssembly));

		using (Assert.Multiple())
		{
			await Assert.That(before.State).IsEqualTo(ScriptSourceState.Found).Because(before.Text);
			await Assert.That(sameAssembly.State).IsEqualTo(ScriptSourceState.Found).Because(sameAssembly.Text);
			await Assert.That(otherAssembly).IsEqualTo(new ScriptSourceResult(ScriptSourceState.Busy, "The code can be shown when the export is finished."));
			await Assert.That(after.State).IsEqualTo(ScriptSourceState.Found).Because("the next question tries it again");
		}
	}

	/// <summary>
	/// The decompiler asks for the other assemblies only after it has the first one, and an export can start in between.
	/// </summary>
	[Test]
	public async Task ExportThatStartsInTheMiddleIsBusyAndNotAnError()
	{
		ViewerTestGame game = new();
		int taken = 0;
		bool isExporting = true;
		ScriptSource source = new(ScriptTestGame.CreateManager(), new FullConfiguration(), action =>
		{
			if (taken > 0 && isExporting)
			{
				return false;
			}
			taken++;
			action();
			return true;
		});

		ScriptSourceResult during = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));
		int takenDuring = taken;
		isExporting = false;
		ScriptSourceResult after = source.Get(ScriptTestGame.AddScript(game, "Shops", "HatShop"));

		using (Assert.Multiple())
		{
			await Assert.That(during.State).IsEqualTo(ScriptSourceState.Busy).Because(during.Text);
			await Assert.That(takenDuring).IsEqualTo(1);
			await Assert.That(after.State).IsEqualTo(ScriptSourceState.Found).Because(after.Text);
		}
	}

	private static ScriptSource Create(IAssemblyManager manager)
	{
		return new(manager, new FullConfiguration(), new ExportJobRunner().TryRunWhileIdle);
	}

	private static byte[] ReadAll(Stream stream)
	{
		byte[] data = new byte[stream.Length];
		stream.Position = 0;
		stream.ReadExactly(data);
		return data;
	}
}
