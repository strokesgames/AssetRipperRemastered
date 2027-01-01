using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

internal class UnityLogReaderTests
{
	[Test]
	[Arguments(UnityLogs.Accepted)]
	[Arguments(UnityLogs.AcceptedByUnity7)]
	public async Task CompiledScriptsAreAccepted(string log)
	{
		UnityLogReader reader = Read(log);

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasCompiled).IsTrue();
			await Assert.That(reader.HasFailed).IsFalse();
			await Assert.That(reader.Errors).IsEmpty();
			await Assert.That(reader.Refusals).IsEmpty();
		}
	}

	[Test]
	public async Task NothingIsKnownBeforeTheScriptsAreCompiled()
	{
		UnityLogReader reader = Read(UnityLogs.Accepted[..UnityLogs.Accepted.IndexOf("AssetDatabase: script", StringComparison.Ordinal)]);

		await Assert.That(reader.HasCompiled).IsFalse();
	}

	[Test]
	public async Task ALibraryThatAToolCannotReadIsARefusalWithoutAnError()
	{
		UnityLogReader reader = Read(UnityLogs.RefusedLibrary);

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasFailed).IsTrue();
			await Assert.That(reader.Errors).IsEmpty();
			await Assert.That(reader.Refusals).IsEquivalentTo(["Unity.XR.Interaction.Toolkit.dll cannot be used, MovedFromExtractor failed: System.NullReferenceException: Object reference not set to an instance of an object."]);
		}
	}

	[Test]
	public async Task EveryErrorIsReadOnce()
	{
		UnityLogReader reader = Read(UnityLogs.Errors);

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasFailed).IsTrue();
			await Assert.That(reader.Refusals).IsEmpty();
			await Assert.That(reader.Errors).IsEquivalentTo(
			[
				new CompilerMessage("Assets/Scripts/Assembly-CSharp/Game/Reader (1).cs", 12, 21, "CS0227", "Unsafe code may only appear if compiling with /unsafe"),
				new CompilerMessage("Assets/Scripts/Shop/Shop.cs", 462, 32, "CS0103", "The name 'Prices' does not exist in the current context"),
			]);
		}
	}

	[Test]
	public async Task ErrorsOfMsBuildHaveThePathOfTheProject()
	{
		UnityLogReader reader = Read("""
			/work/Unity/Assets/Scripts/Shop/Shop.cs(4,2): error CS0103: The name 'Prices' does not exist in the current context [/work/Unity/Library/Shop.gen.csproj]
			AssetDatabase: script compilation time: 12.5s
			""");

		await Assert.That(reader.Errors).IsEquivalentTo([new CompilerMessage("Assets/Scripts/Shop/Shop.cs", 4, 2, "CS0103", "The name 'Prices' does not exist in the current context")]);
	}

	[Test]
	public async Task ErrorsOutsideOfTheScriptsAreRefusals()
	{
		UnityLogReader reader = Read("""
			Library\PackageCache\com.unity.timeline@1.7.6\Runtime\Clip.cs(4,2): error CS0246: The type or namespace name 'Video' could not be found
			error CS0006: Metadata file 'Shop.dll' could not be found
			AssetDatabase: script compilation time: 12.5s
			Scripts have compiler errors.
			""");

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasFailed).IsTrue();
			await Assert.That(reader.Errors).IsEmpty();
			await Assert.That(reader.Refusals).IsEquivalentTo(
			[
				"Library/PackageCache/com.unity.timeline@1.7.6/Runtime/Clip.cs: CS0246: The type or namespace name 'Video' could not be found",
				"CS0006: Metadata file 'Shop.dll' could not be found",
			]);
		}
	}

	[Test]
	public async Task ErrorsThatUnityRepairedItselfAreForgotten()
	{
		UnityLogReader reader = Read($"""
			{UnityLogs.Errors[..UnityLogs.Errors.IndexOf("AssetDatabase: script", StringComparison.Ordinal)]}
			*** Tundra build success (2.60 seconds), 7 items updated, 505 evaluated
			AssetDatabase: script compilation time: 12.5s
			""");

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasCompiled).IsTrue();
			await Assert.That(reader.HasFailed).IsFalse();
			await Assert.That(reader.Errors).IsEmpty();
		}
	}

	[Test]
	public async Task AFailureWithoutAReasonHasTheLineBeforeIt()
	{
		UnityLogReader reader = Read("""
			Assembly with name 'Shop' already exists (Assets/Scripts/Shop/Shop.asmdef)
			UnityEngine.StackTraceUtility:ExtractStackTrace ()

			AssetDatabase: script compilation time: 0.5s
			Scripts have compiler errors.
			""");

		await Assert.That(reader.Refusals).IsEquivalentTo(["Assembly with name 'Shop' already exists (Assets/Scripts/Shop/Shop.asmdef)"]);
	}

	[Test]
	[Arguments("No valid Unity Editor license found. Please activate your license.\nExiting without the bug reporter.", "No valid Unity Editor license found. Please activate your license.")]
	[Arguments("Initiating legacy licensing module\n\nLICENSE SYSTEM [20261230 23:13:20] Unity license information is invalid.\nBatchMode: Unity has not been activated with a valid License. Could be a new activation or renewal...\nCurrent license is invalid and cannot be activated. You must delete the license file and then activate a new license on current machine.\nExiting without the bug reporter. Application will terminate with return code 0", "BatchMode: Unity has not been activated with a valid License. Could be a new activation or renewal...")]
	[Arguments("Aborting batchmode due to failure:\nFatal Error! It looks like another Unity instance is running with this project open.", "Aborting batchmode due to failure: Fatal Error! It looks like another Unity instance is running with this project open.")]
	[Arguments("An error occurred while resolving packages:\n  Project has invalid dependencies:\n    com.unity.shop: Package [com.unity.shop@1.0.0] cannot be found\nExiting without the bug reporter. Application will terminate with return code 1", "An error occurred while resolving packages: Project has invalid dependencies: com.unity.shop: Package [com.unity.shop@1.0.0] cannot be found")]
	public async Task TheReasonForAnEarlyEndIsFound(string log, string reason)
	{
		UnityLogReader reader = Read(log);

		using (Assert.Multiple())
		{
			await Assert.That(reader.HasCompiled).IsFalse();
			await Assert.That(reader.Problem).IsEqualTo(reason);
		}
	}

	private static UnityLogReader Read(string log)
	{
		UnityLogReader reader = new(UnityLogs.Project);
		foreach (string line in log.ReplaceLineEndings("\n").Split('\n'))
		{
			reader.Read(line);
		}
		reader.Finish();
		return reader;
	}
}
