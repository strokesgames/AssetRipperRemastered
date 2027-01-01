using AssetRipper.Export.Tests.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.Collections.Concurrent;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests the order, the stand-ins and the results of <see cref="ScriptCompiler"/> with a compiler that only looks for the word <c>wrong</c>.
/// </summary>
internal class ScriptCompilerTests
{
	private readonly FakeProject project = new();
	private readonly FakeEditor editor = FakeEditor.Create("2022.3.62f3");
	private readonly ConcurrentQueue<Run> runs = new();

	[Before(HookType.Test)]
	public void SetUp()
	{
		project.Add("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.62f1\n");
		project.Add("ProjectSettings/ProjectSettings.asset", "PlayerSettings:\n  apiCompatibilityLevel: 3\n  allowUnsafeCode: 1\n");
		AddAssembly("Library");
		AddAssembly("Middle", "Library");
		project.Add("Assets/Scripts/Assembly-CSharp/Game.cs");
		project.AddGameAssemblies("Library", "Middle", "Assembly-CSharp", "Other");
	}

	[After(HookType.Test)]
	public void TearDown()
	{
		project.Dispose();
		editor.Dispose();
	}

	[Test]
	public async Task EveryAssemblyIsCompiledAgainstTheNewLibrariesOfOthers()
	{
		IReadOnlyDictionary<string, AssemblyCompilation> results = CreateCompiler().Compile(null, null);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', runs.Select(run => run.Name))).IsEqualTo("Library Middle Assembly-CSharp");
			foreach (AssemblyCompilation result in results.Values)
			{
				await Assert.That(result.Errors).IsEmpty();
				await Assert.That(result.StandIns).IsEmpty();
				await Assert.That(Path.GetFileName(result.Library)).IsEqualTo($"{result.Name}.dll").Because("the compiler takes the name of the assembly from the file");
				await Assert.That(result.Library).StartsWith(project.Files.WorkPath);
			}
			await Assert.That(runs.Last().References).Contains(results["Library"].Library!);
			await Assert.That(runs.Last().References).Contains(results["Middle"].Library!);
			await Assert.That(runs.Last().References.Any(reference => reference.StartsWith(project.GameAssemblies, StringComparison.Ordinal))).IsFalse();
		}
	}

	[Test]
	public async Task LibraryOfTheGameStandsInForAnAssemblyWithErrors()
	{
		project.Add("Assets/Scripts/Library/Library.cs", "wrong");
		ScriptCompiler compiler = CreateCompiler();

		IReadOnlyDictionary<string, AssemblyCompilation> first = compiler.Compile(null, null);
		project.Files.WriteText("Assets/Scripts/Library/Library.cs", "right");
		IReadOnlyDictionary<string, AssemblyCompilation> second = compiler.Compile(["Library"], null);
		IReadOnlyDictionary<string, AssemblyCompilation> third = compiler.Compile(["Middle", "Assembly-CSharp"], null);

		using (Assert.Multiple())
		{
			await Assert.That(first["Library"].Library).IsNull();
			await Assert.That(first["Library"].Errors).IsEquivalentTo([new CompilerMessage("Assets/Scripts/Library/Library.cs", 1, 2, "CS0103", "The name 'wrong' does not exist in the current context")]);
			await Assert.That(first["Middle"].StandIns).IsEquivalentTo(["Library"]);
			await Assert.That(first["Assembly-CSharp"].StandIns).IsEquivalentTo(["Library"]).Because("the assembly in the middle has a library of its own");
			await Assert.That(runs.First(run => run.Name == "Middle").References).Contains(Path.Combine(project.GameAssemblies, "Library.dll"));

			await Assert.That(second.Keys).IsEquivalentTo(["Library"]);
			await Assert.That(third["Middle"].StandIns).IsEmpty();
			await Assert.That(runs.Last(run => run.Name == "Middle").References).Contains(second["Library"].Library!);
		}
	}

	[Test]
	public async Task AssemblyThatGetsErrorsLosesItsLibrary()
	{
		ScriptCompiler compiler = CreateCompiler();
		compiler.Compile(null, null);

		project.Files.WriteText("Assets/Scripts/Library/Library.cs", "wrong");
		compiler.Compile(["Library"], null);

		await Assert.That(compiler.Compile(["Middle"], null)["Middle"].StandIns).IsEquivalentTo(["Library"]);
	}

	[Test]
	public async Task RepairedVersionIsCompiledAndNamedAsTheFileOfTheProject()
	{
		project.Files.WriteText("Assets/Scripts/Assembly-CSharp/Game.cs", "wrong");

		AssemblyCompilation result = CreateCompiler().Compile(["Assembly-CSharp"], null)["Assembly-CSharp"];

		using (Assert.Multiple())
		{
			await Assert.That(runs.Single().Sources.Single()).StartsWith(project.Files.WorkPath);
			await Assert.That(result.Errors.Single().File).IsEqualTo("Assets/Scripts/Assembly-CSharp/Game.cs");
			await Assert.That(result.StandIns).IsEquivalentTo(["Library", "Middle"]).Because("nobody has compiled them yet");
		}
	}

	[Test]
	public async Task ArgumentsAreThoseOfTheProject()
	{
		project.AddLibrary("Assets/Plugins/Managed.dll");
		project.Files.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll");

		CreateCompiler().Compile(["Assembly-CSharp", "Library"], null);

		Run game = runs.Single(run => run.Name == "Assembly-CSharp");
		using (Assert.Multiple())
		{
			await Assert.That(game.Lines).Contains("-langversion:9.0");
			await Assert.That(game.Lines).Contains("-unsafe+");
			await Assert.That(game.Lines.Any(line => line.StartsWith("-analyzer:", StringComparison.Ordinal))).IsTrue();
			await Assert.That(game.Lines.Any(line => line.StartsWith("-additionalfile:", StringComparison.Ordinal) && line.EndsWith("UnityAdditionalFile.txt\"", StringComparison.Ordinal))).IsTrue();
			await Assert.That(game.References.Select(reference => Path.GetFileName(reference))).Contains("Managed.dll");
			await Assert.That(game.References.Select(reference => Path.GetFileName(reference))).Contains("Mono.Security.dll");
			await Assert.That(game.References.Select(reference => Path.GetFileName(reference))).Contains("UnityEngine.CoreModule.dll");
			await Assert.That(game.References.Select(reference => Path.GetFileName(reference))).DoesNotContain("UnityEditor.Graphs.dll");
			await Assert.That(runs.Single(run => run.Name == "Library").References.Select(reference => Path.GetFileName(reference))).Contains("UnityEditor.Graphs.dll");
		}
	}

	[Test]
	public async Task ProjectIsReadAgainAfterADefinitionChanged()
	{
		ScriptCompiler compiler = CreateCompiler();
		project.Files.WriteText("Assets/Scripts/Library/Library.asmdef", """{ "name": "Library", "references": ["Other", "Third"] }""");
		AddAssembly("Third");

		compiler.ReadProjectAgain();
		compiler.Compile(null, null);

		using (Assert.Multiple())
		{
			await Assert.That(compiler.Project.Assemblies.Select(assembly => assembly.Name)).IsEquivalentTo(["Assembly-CSharp", "Library", "Middle", "Third"]);
			await Assert.That(string.Join(' ', runs.Select(run => run.Name))).IsEqualTo("Third Library Middle Assembly-CSharp");
		}
	}

	[Test]
	public async Task PackageHasTheLibraryOfTheGameUntilUnityHasMadeTheRealOne()
	{
		project.AddManifest("com.unity.timeline");
		project.AddGameAssemblies("Unity.Timeline");
		project.Add("Shadow/Library/ScriptAssemblies/Unity.Timeline.dll", "real");
		ScriptCompiler compiler = CreateCompiler();

		AssemblyCompilation before = compiler.Compile(["Assembly-CSharp"], null)["Assembly-CSharp"];
		compiler.UseUnityResults(Path.Combine(project.Files.ProjectPath, "Shadow"));
		Directory.Delete(Path.Combine(project.Files.ProjectPath, "Shadow"), true);
		compiler.Compile(["Assembly-CSharp"], null);

		string real = runs.Last().References.Single(reference => reference.EndsWith("Unity.Timeline.dll", StringComparison.Ordinal));
		using (Assert.Multiple())
		{
			await Assert.That(compiler.Project.Packages).Contains("Unity.Timeline");
			await Assert.That(runs.First().References).Contains(Path.Combine(project.GameAssemblies, "Unity.Timeline.dll"));
			await Assert.That(before.StandIns).DoesNotContain("Unity.Timeline").Because("it never compiles, so nobody could wait for it");
			await Assert.That(await File.ReadAllTextAsync(real)).IsEqualTo("real");
		}
	}

	[Test]
	public async Task ReferencesThatUnityHasInAdditionAreFound()
	{
		project.Add("Library/Bee/artifacts/1900b0aE.dag/Middle.rsp", $"""
			-r:"/Editor/Data/Managed/UnityEngine/UnityEngine.New.dll"
			-r:"/Editor/Data/PlaybackEngines/AndroidPlayer/Unity.Android.Types.dll"
			-r:"Library/Bee/artifacts/1900b0aE.dag/Library.ref.dll"
			""");
		ScriptCompiler compiler = CreateCompiler();

		IReadOnlyList<string> differences = compiler.FindDifferences(new UnityCompilation(project.Files.ProjectPath));

		using (Assert.Multiple())
		{
			await Assert.That(differences).Contains("Unity gives Middle the reference UnityEngine.New, the repair does not.");
			await Assert.That(differences).Contains("The repair gives Middle the reference mscorlib, Unity does not.");
			await Assert.That(differences.Any(difference => difference.Contains("Android") || difference.Contains("reference Library,"))).IsFalse();
		}
	}

	[Test]
	public async Task CompilerThatEndsWithoutAReasonIsStartedOnceMore()
	{
		int count = 0;
		ScriptCompiler compiler = CreateCompiler(run => run.Name == "Library" && count++ == 0 ? new ToolResult(134, "Out of memory.\n") : null);

		await Assert.That(compiler.Compile(["Library"], null)["Library"].Library).IsNotNull();
		await Assert.That(count).IsEqualTo(2);
	}

	[Test]
	public async Task CompilerThatNeverSaysWhatIsWrongIsNoErrorOfTheScripts()
	{
		ScriptCompiler compiler = CreateCompiler(run => run.Name == "Library" ? new ToolResult(134, $"Cannot read {Path.Combine(project.Files.WorkPath, "file")}.\n") : null);

		await Assert.That(() => compiler.Compile(null, null)).Throws<ScriptCompilerException>().WithMessage("The C# compiler ended with 134 and without an error for Library. It said: Cannot read file.");
		await Assert.That(runs.Any(run => run.Name == "Middle")).IsFalse().Because("nothing else is started after that");
	}

	[Test]
	public async Task MessagesHaveNoAbsolutePath()
	{
		ScriptCompiler compiler = CreateCompiler(_ => new ToolResult(1, $"error CS0009: Metadata file '{Path.Combine(editor.DataFolder, "Managed", "a.dll")}' could not be opened, '{project.GameAssemblies.Replace('\\', '/')}/b.dll' neither\n"));

		AssemblyCompilation result = compiler.Compile(["Library"], null)["Library"];

		await Assert.That(result.Errors.Single().Text).IsEqualTo($"Metadata file '{Path.Combine("Managed", "a.dll")}' could not be opened, 'b.dll' neither");
	}

	[Test]
	public async Task CancelEndsTheCompilerAndStartsNoOther()
	{
		using ExportControl control = new();
		ScriptCompiler compiler = CreateCompiler(run =>
		{
			control.Cancel();
			run.Token.ThrowIfCancellationRequested();
			return null;
		});

		await Assert.That(() => compiler.Compile(null, control)).Throws<OperationCanceledException>();
		await Assert.That(string.Join(' ', runs.Select(run => run.Name))).IsEqualTo("Library");
	}

	[Test]
	public async Task ProgressCountsTheAssemblies()
	{
		using ExportControl control = new();

		CreateCompiler().Compile(null, control);

		await Assert.That(control.GetSnapshot().Current).IsEqualTo(3);
		await Assert.That(control.GetSnapshot().Total).IsEqualTo(3);
	}

	[Test]
	public async Task ProjectItselfIsOnlyRead()
	{
		string before = Describe();

		CreateCompiler().Compile(null, null);

		await Assert.That(Describe()).IsEqualTo(before);

		string Describe()
		{
			return string.Join('\n', Directory.EnumerateFiles(project.Files.ProjectPath, "*", SearchOption.AllDirectories).Select(file => $"{file} {File.GetLastWriteTimeUtc(file):O} {File.ReadAllText(file)}").Order(StringComparer.Ordinal));
		}
	}

	private void AddAssembly(string name, params string[] references)
	{
		project.AddDefinition($"Assets/Scripts/{name}/{name}.asmdef", name, references);
		project.Add($"Assets/Scripts/{name}/{name}.cs");
	}

	/// <param name="answer">Answers for the compiler, or gives null to let it look at the scripts.</param>
	private ScriptCompiler CreateCompiler(Func<Run, ToolResult?>? answer = null)
	{
		return new ScriptCompiler(editor.Installation, project.Files, project.GameAssemblies, (responseFile, token) => Compile(responseFile, answer, token));
	}

	private ToolResult Compile(string responseFile, Func<Run, ToolResult?>? answer, CancellationToken token)
	{
		Run run = new([.. File.ReadAllLines(responseFile)], token);
		runs.Enqueue(run);
		if (answer?.Invoke(run) is { } result)
		{
			return result;
		}
		string[] wrong = [.. run.Sources.Where(source => File.ReadAllText(source).Contains("wrong", StringComparison.Ordinal))];
		if (wrong.Length > 0)
		{
			return new ToolResult(1, string.Concat(wrong.Select(source => $"{source}(1,2): error CS0103: The name 'wrong' does not exist in the current context\n")));
		}
		File.WriteAllText(run.Library, "");
		return new ToolResult(0, "");
	}

	/// <param name="Lines">The lines of the response file.</param>
	/// <param name="Token">Cancelled when the compiler has to end.</param>
	private sealed record Run(string[] Lines, CancellationToken Token)
	{
		public string Library => GetPaths("-out:").Single();
		public string Name => Path.GetFileNameWithoutExtension(Library);
		public string[] References => GetPaths("-reference:");
		public string[] Sources => GetPaths("");

		private string[] GetPaths(string start)
		{
			return [.. Lines.Where(line => line.StartsWith($"{start}\"", StringComparison.Ordinal)).Select(line => line[(start.Length + 1)..^1])];
		}
	}
}
