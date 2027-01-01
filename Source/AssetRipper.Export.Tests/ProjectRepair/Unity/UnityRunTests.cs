using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

/// <summary>
/// Tests <see cref="UnityRun"/> with a small program in the place of Unity.
/// </summary>
internal class UnityRunTests
{
	private const string Log = "Logs/ProjectRepair.log";
	private static readonly string[] Assemblies = ["Assembly-CSharp", "Shop"];

	private static readonly UnityRunTimes Times = new(
		TimeSpan.FromMilliseconds(50),
		TimeSpan.FromMilliseconds(200),
		TimeSpan.FromSeconds(1),
		TimeSpan.FromSeconds(60),
		TimeSpan.FromSeconds(60),
		TimeSpan.FromSeconds(60));

	[Test]
	public async Task CompiledScriptsAreAcceptedAndUnityIsEnded()
	{
		using RepairFolder folder = new();
		TestProgram program = Build(Write(new TestProgram(), folder, UnityLogs.Accepted)).Hang();

		UnityProofResult result = await Run(folder, program, Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.Accepted);
			await Assert.That(result.ShadowProject).IsEqualTo(folder.ShadowPath);
			await Assert.That(CanBeDeleted(folder)).IsTrue();
		}
	}

	[Test]
	public async Task TheExitCodeDoesNotMatter()
	{
		using RepairFolder folder = new();
		TestProgram program = Build(Write(new TestProgram(), folder, UnityLogs.Accepted)).Add("exit 1", "exit 1");

		await Assert.That((await Run(folder, program, Times)).State).IsEqualTo(UnityProofState.Accepted);
	}

	[Test]
	public async Task AMissingAssemblyIsNoSuccess()
	{
		using RepairFolder folder = new();

		UnityProofResult result = await Run(folder, Write(new TestProgram(), folder, UnityLogs.Accepted), Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.CouldNotCheck);
			await Assert.That(result.Message).IsEqualTo("Unity compiled the scripts, but Assembly-CSharp, Shop are missing.");
		}
	}

	[Test]
	public async Task ErrorsAreARefusal()
	{
		using RepairFolder folder = new();

		UnityProofResult result = await Run(folder, Write(new TestProgram(), folder, UnityLogs.Errors), Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.Refused);
			await Assert.That(result.Errors.Select(error => error.File ?? "")).IsEquivalentTo(["Assets/Scripts/Assembly-CSharp/Game/Reader (1).cs", "Assets/Scripts/Shop/Shop.cs"]);
		}
	}

	[Test]
	public async Task ALibraryThatUnityCannotReadIsARefusal()
	{
		using RepairFolder folder = new();

		// The assemblies of the last build do not make it a success.
		UnityProofResult result = await Run(folder, Build(Write(new TestProgram(), folder, UnityLogs.RefusedLibrary)).Hang(), Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.Refused);
			await Assert.That(result.Errors).IsEmpty();
			await Assert.That(result.Refusals.Single()).StartsWith("Unity.XR.Interaction.Toolkit.dll cannot be used");
		}
	}

	[Test]
	public async Task AnEndWithoutAnAnswerHasTheReason()
	{
		using RepairFolder folder = new();

		UnityProofResult result = await Run(folder, Write(new TestProgram(), folder, "No valid Unity Editor license found. Please activate your license."), Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.CouldNotCheck);
			await Assert.That(result.Message).IsEqualTo("Unity ended before it compiled the scripts: No valid Unity Editor license found. Please activate your license.");
		}
	}

	[Test]
	public async Task AProgramThatWritesNothingIsNoSuccess()
	{
		using RepairFolder folder = new();

		UnityProofResult result = await Run(folder, new TestProgram(), Times);

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.CouldNotCheck);
			await Assert.That(result.Message).Contains("its log is empty");
		}
	}

	[Test]
	public async Task AProgramThatHangsIsEnded()
	{
		using RepairFolder folder = new();
		TestProgram program = Write(new TestProgram(), folder, "Initialize engine version\n").StartChild().Hang();

		UnityProofResult result = await Run(folder, program, Times with { Silence = TimeSpan.FromSeconds(12) });

		using (Assert.Multiple())
		{
			await Assert.That(result.State).IsEqualTo(UnityProofState.CouldNotCheck);
			await Assert.That(result.Message).Contains("did nothing").And.Contains("Initialize engine version");
			await Assert.That(CanBeDeleted(folder)).IsTrue();
		}
	}

	[Test]
	public async Task AProgramThatWorksIsNotSilent()
	{
		using RepairFolder folder = new();

		UnityProofResult result = await Run(folder, new TestProgram().Work(), Times with { Silence = TimeSpan.FromSeconds(6), Total = TimeSpan.FromSeconds(12) });

		await Assert.That(result.Message).Contains("was not done");
	}

	[Test]
	public async Task CancelEndsTheProgram()
	{
		using RepairFolder folder = new();
		using CancellationTokenSource source = new();
		source.CancelAfter(TimeSpan.FromMilliseconds(500));
		long start = Stopwatch.GetTimestamp();

		using (Assert.Multiple())
		{
			await Assert.That(async () => await Run(folder, new TestProgram().StartChild().Hang(), Times, source.Token)).Throws<OperationCanceledException>();
			await Assert.That(Stopwatch.GetElapsedTime(start)).IsLessThan(TimeSpan.FromSeconds(50));
			await Assert.That(CanBeDeleted(folder)).IsTrue();
		}
	}

	private static async Task<UnityProofResult> Run(RepairFolder folder, TestProgram program, UnityRunTimes times, CancellationToken token = default)
	{
		ShadowProject shadow = new(folder.Files, folder.ShadowPath);
		shadow.Write(RepairFolder.Project, "2022.3.62f3", CancellationToken.None);
		UnityRun run = new(program.Save(folder.EditorPath, "Unity"), shadow, times);
		return await Task.Run(() => run.Run(Assemblies, token), CancellationToken.None);
	}

	private static TestProgram Write(TestProgram program, RepairFolder folder, string log)
	{
		string path = Path.Combine(folder.EditorPath, "prepared.log");
		Directory.CreateDirectory(folder.EditorPath);
		File.WriteAllText(path, log);
		return program.Copy(path, Log);
	}

	private static TestProgram Build(TestProgram program)
	{
		program.Add("mkdir Library\\ScriptAssemblies", "mkdir -p Library/ScriptAssemblies");
		foreach (string assembly in Assemblies)
		{
			program.Copy("Packages/manifest.json", $"Library/ScriptAssemblies/{assembly}.dll");
		}
		return program;
	}

	/// <summary>
	/// On Windows, the folder that a program runs in cannot be deleted, so this shows that nothing is left.
	/// </summary>
	private static bool CanBeDeleted(RepairFolder folder)
	{
		for (int attempt = 0; attempt < 50; attempt++)
		{
			try
			{
				Directory.Delete(folder.ShadowPath, true);
				return true;
			}
			catch (IOException)
			{
				Thread.Sleep(100);
			}
		}
		return false;
	}
}
