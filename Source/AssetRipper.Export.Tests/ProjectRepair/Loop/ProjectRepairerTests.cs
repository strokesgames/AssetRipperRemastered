using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Tests a whole repair of the export of a small game: what ends up in the project and in the report.
/// </summary>
[NotInParallel(nameof(ExportedGame))]
internal class ProjectRepairerTests
{
	private static readonly RepairError[] NoErrors = [];

	[Test]
	public async Task ARepairedScriptIsSavedAndTheOldOneIsKept()
	{
		using ExportedGame game = await ExportedGame.Create();
		string before = game.Read(ExportedGame.DoorFile);
		Dictionary<string, string> content = game.Content;

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.Call("First", "CS1", "Repaired")]);

		RepairedPlace change = result.Changes.Single();
		content.Remove(ExportedGame.DoorFile);
		Dictionary<string, string> after = game.Content;
		after.Remove(ExportedGame.DoorFile);
		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.Message).IsEqualTo("The scripts compile with the compiler of Unity 2022.3.62f3. Unity itself was not asked. 1 error was repaired, no code was lost. The other repaired methods are proven to do the same as before.");
			await Assert.That((result.ErrorsBefore, result.ErrorsAfter, result.Rounds)).IsEqualTo((1, 0, 2));
			await Assert.That(change.File).IsEqualTo(ExportedGame.DoorFile);
			await Assert.That(change.Member).IsEqualTo("Open()");
			await Assert.That(change.Methods.Single()).IsEqualTo("System.Void Game.Door::Open()");
			await Assert.That(change.Logic).IsEqualTo(LogicResult.Same);
			await Assert.That(change.WhyNotLess).IsNull();
			await Assert.That(game.Read(ExportedGame.DoorFile)).IsEqualTo(before.Replace("speed++;", "Repaired();"));
			await Assert.That(after).IsEquivalentTo(content).Because("no other file may change");
			await Assert.That(await File.ReadAllTextAsync(Path.Combine(game.RepairFolder, "Before", ExportedGame.DoorFile))).IsEqualTo(before);
			await Assert.That(await File.ReadAllTextAsync(Path.Combine(game.RepairFolder, "RepairReport.json"))).IsEqualTo(result.ToJson());
			await Assert.That(Directory.EnumerateFileSystemEntries(game.RepairFolder).Select(path => Path.GetFileName(path))).IsEquivalentTo(["Before", "RepairJournal.json", "RepairReport.json", "RepairReport.md"]);
		}
	}

	[Test]
	public async Task AProjectWithoutErrorsStaysAsItIs()
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.Message).IsEqualTo("The scripts compile with the compiler of Unity 2022.3.62f3. Unity itself was not asked. Nothing was changed.");
			await Assert.That(result.Logic.UntouchedSame).IsGreaterThan(8);
			await Assert.That(game.Content).IsEquivalentTo(content);
			await Assert.That(File.Exists(Path.Combine(game.RepairFolder, "RepairJournal.json"))).IsFalse();
		}
	}

	[Test]
	public async Task ARepairThatChangesAMethodIsTakenBackAndNothingElseIsLost()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("speed--", "CS2").WithError("return 40", "CS3", "Gate.cs");
		FakeCheck check = new FakeCheck().With("Open", "Wrong();");

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Call("Wrong", "CS1", "Wrong"), FakeRepair.Call("Right", "CS1", "Right"), FakeRepair.Call("Close", "CS2", "Close2"), FakeRepair.Call("Gate", "CS3", "Gate2"), FakeRepair.EmptyBody()], check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["Right", "Close", "Gate"]);
			await Assert.That(result.Logic.RepairedSame).IsEqualTo(3);
			await Assert.That(result.Logic.Emptied).IsEqualTo(0);
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(0);
			await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("Right();").And.Contains("Close2();").And.DoesNotContain("Wrong();");
		}
	}

	[Test]
	public async Task AMethodIsEmptiedWhenEveryRepairChangesIt()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeRepair[] wrong = [.. Enumerable.Range(1, 8).Select(i => FakeRepair.Call($"Wrong{i}", "CS1", $"Wrong{i}"))];

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [.. wrong, FakeRepair.EmptyBody()], new FakeCheck().With("Open", "Wrong"));

		RepairedPlace change = result.Changes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(string.Concat(wrong.Select(repair => repair.Uses))).IsEqualTo("11111000").Because("after five of them only an empty body is left");
			await Assert.That(change.Effect).IsEqualTo(RepairEffect.EmptiesBody);
			await Assert.That(change.CompilerMessage).IsEqualTo("There is 'speed++'");
			await Assert.That(change.WhyNotLess).IsNotNull();
			await Assert.That(result.Logic.Emptied).IsEqualTo(1);
			await Assert.That(result.Message).Contains("1 method had to be emptied");
			await Assert.That(game.Read(ExportedGame.DoorFile)).DoesNotContain("Wrong");
		}
	}

	[Test]
	public async Task ARepairThatIsNeededStaysAndTheChangedMethodIsEmptied()
	{
		using ExportedGame game = await ExportedGame.Create();
		// Without this repair the class does not compile, and nothing else can help.
		FakeCompiler compiler = new FakeCompiler().WithError("private int speed", "CS5");

		ProjectRepairResult result = game.Repair(compiler, [PublicField("Open"), FakeRepair.EmptyBody()], new FakeCheck().With("Open", "public int speed"));

		string text = game.Read(ExportedGame.DoorFile);
		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["PublicField", "EmptyBody"]);
			await Assert.That(result.Changes[0].WhyNotLess).IsEqualTo("PublicField is needed here, but the method did something else after it.");
			await Assert.That(result.Logic.Emptied).IsEqualTo(1);
			await Assert.That(text).Contains("public int speed").And.Contains("speed--;").And.DoesNotContain("speed++;");
		}
	}

	/// <summary>
	/// Nothing is wrong for the compiler, but it calls another method than the game.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AMethodThatIsDifferentWithoutAnErrorIsWrittenMoreExactly(bool helps)
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;
		FakeRepair repair = new("Exact", RepairLevel.Spelling, CompilerMessage.NoError, place =>
		{
			((IdentifierExpression)((InvocationExpression)place.Node).Target).Identifier = "Exact";
			return new RepairChange(RepairEffect.SameCode, "The call is exact.", []);
		});
		FakeCheck check = helps ? new FakeCheck().With("Depth", "return Twice(start)") : new FakeCheck().With("Depth", "");

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [repair, FakeRepair.EmptyBody()], check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			if (helps)
			{
				await Assert.That(result.Message).IsEqualTo("The scripts compile with the compiler of Unity 2022.3.62f3. Unity itself was not asked. 2 places were written in another way, because the compiler understood something else than the game does, no code was lost. The other repaired methods are proven to do the same as before.");
				await Assert.That(result.Changes.Select(change => (change.Repair, change.Code, change.Logic))).IsEquivalentTo([("Exact", "", (LogicResult?)LogicResult.Same), ("Exact", "", LogicResult.Same)]);
				await Assert.That(game.Read(ExportedGame.GateFile)).Contains("return Exact(start)");
			}
			else
			{
				await Assert.That(result.Changes).IsEmpty().Because("a change that does not help has no reason");
				await Assert.That(result.Notes.Single()).IsEqualTo("1 method looks different from the one in the game. The repair did not change it: the export wrote it like that, or the comparison did not understand it: Depth");
				await Assert.That(result.Message).Contains("Nothing was changed. Attention: 1 method does something else than in the game, or the comparison did not understand it.");
				await Assert.That(game.Content).IsEquivalentTo(content);
			}
		}
	}

	[Test]
	public async Task AnAliasIsNotBlamedForAMethodThatTheExportChanged()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", condition: text => !text.Contains("using more"));

		// The methods Count and Add have the name "more" in their source and are different with and without the alias.
		FakeRepair alias = FakeRepair.Alias("Alias", "CS1", "more");
		ProjectRepairResult result = game.Repair(compiler, [alias, FakeRepair.EmptyBody()], new FakeCheck().With("Count", "").With("Add", ""));

		using (Assert.Multiple())
		{
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["Alias"]);
			await Assert.That(result.Rounds).IsEqualTo(5).Because("one experiment is enough for both methods: with the alias, without it, and with it again");
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(2);
			await Assert.That(result.Notes.Single()).IsEqualTo("2 methods look different from the ones in the game. The repair did not change them: the export wrote them like that, or the comparison did not understand them: Add, Count");
			await Assert.That(result.DifferentMethods.Select(method => method.Method)).IsEquivalentTo(["Add", "Count"]);
			await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("speed++;").And.Contains("using more = ");
		}
	}

	[Test]
	public async Task AnAliasThatChangesAnotherMethodIsTakenBack()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", condition: text => !text.Contains("using more"));

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Alias("Alias", "CS1", "more"), FakeRepair.Call("Right", "CS1", "Right")], new FakeCheck().With("Count", "using more = "));

		using (Assert.Multiple())
		{
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["Right"]);
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(0);
			await Assert.That(game.Read(ExportedGame.DoorFile)).DoesNotContain("using more = ");
		}
	}

	/// <summary>
	/// The method already used the type that the alias names, so there is nothing to find out.
	/// </summary>
	[Test]
	public async Task AnAliasForTheTypeThatAMethodMeansIsNoSuspect()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", condition: text => !text.Contains("using Func = "));

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Alias("Alias", "CS1", "Func", "System.Func"), FakeRepair.EmptyBody()], new FakeCheck().With("Add", ""));

		using (Assert.Multiple())
		{
			await Assert.That(result.Rounds).IsEqualTo(2);
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["Alias"]);
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(1);
		}
	}

	/// <summary>
	/// A new method can take the calls away from another one, although no body changed.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnAddedMethodThatGetsTheCallsOfAnotherOneIsTakenBack(bool gameHasIt)
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("class Gate", "CS7", "Gate.cs", text => !text.Contains("void "));
		FakeCheck check = gameHasIt ? new FakeCheck().With("Count", "void Count()") : new FakeCheck().WithNew("System.Void Game.Gate::Count()", "void Count()");

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.NewMethod("Wrong", "CS7", "Count"), FakeRepair.NewMethod("Right", "CS7", "Other")], check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.Changes.Select(change => change.Repair)).IsEquivalentTo(["Right"]);
			await Assert.That(result.Logic.UntouchedDifferent).IsEqualTo(0);
			await Assert.That(game.Read(ExportedGame.GateFile)).Contains("void Other()").And.DoesNotContain("void Count()");
		}
	}

	[Test]
	public async Task OneChangedMethodDoesNotCostTheOthersTheirAlias()
	{
		using ExportedGame game = await ExportedGame.Create();
		// Three methods need the alias. Without it, all of them would be empty.
		FakeCompiler compiler = new();
		foreach (string marker in (string[])["speed++", "speed--", "return more + 7"])
		{
			compiler.WithError(marker, "CS1", condition: text => !text.Contains("using Name"));
		}
		FakeRepair alias = FakeRepair.Alias("Alias", "CS1", "Name");
		FakeRepair repair = new("Alias", RepairLevel.Spelling, "CS1", place =>
		{
			IEnumerable<IEntity> methods = place.Script.Tree.Descendants.OfType<MethodDeclaration>().Select(method => (IEntity)method.GetSymbol()!);
			return alias.TryRepair(place) is { } change ? change with { Members = [.. methods] } : null;
		});

		ProjectRepairResult result = game.Repair(compiler, [repair, FakeRepair.EmptyBody()], new FakeCheck().With("Close", "using Name = "));

		using (Assert.Multiple())
		{
			await Assert.That(result.Changes.Select(change => $"{change.Repair} {change.Member}")).IsEquivalentTo(["EmptyBody Close()", "Alias Open()"]);
			await Assert.That(result.Logic.Emptied).IsEqualTo(1);
			await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("using Name = ").And.Contains("speed++;").And.Contains("return more + 7;").And.DoesNotContain("speed--;");
		}
	}

	[Test]
	public async Task AnAssemblyWithErrorsKeepsItsCode()
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("class Gate", "CS9", "Gate.cs");

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.ErrorsLeft);
			await Assert.That(result.Message).IsEqualTo("2 errors are left in 1 assembly with the compiler of Unity 2022.3.62f3. Nothing was changed.");
			await Assert.That(result.Errors.Select(error => error.Code)).IsEquivalentTo(["CS1", "CS9"]);
			await Assert.That(result.Changes).IsEmpty();
			await Assert.That(game.Content).IsEquivalentTo(content);
		}
	}

	[Test]
	public async Task GentleRepairsOfAnAssemblyWithErrorsAreCountedAsNotCompared()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("class Gate", "CS9", "Gate.cs");

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Call("First", "CS1", "First")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Logic).IsEqualTo(RepairLogic.Nothing with { RepairedNotCompared = 1 });
			await Assert.That(result.Message).Contains("1 repaired method could not be compared with the code before the repair, because the assembly still has errors.");
			await Assert.That(game.Read(ExportedGame.DoorFile)).Contains("First();");
		}
	}

	/// <summary>
	/// A package of Unity can use something of the engine that only this patch has.
	/// </summary>
	[Test]
	[Arguments("2022.3.62f3", true, 0)]
	[Arguments("2022.3.55f1", true, 1)]
	[Arguments("2022.3.55f1", false, 0)]
	public async Task LossesWithAnotherPatchOfTheEditorAreExplained(string version, bool losesCode, int notes)
	{
		using ExportedGame game = await ExportedGame.Create();
		game.EditorVersion = version;

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [losesCode ? FakeRepair.EmptyBody() : FakeRepair.Call("First", "CS1", "First")]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Changes.Count).IsEqualTo(1);
			await Assert.That(result.Notes.Count).IsEqualTo(notes);
			await Assert.That(result.Notes.All(note => note.StartsWith("The game was made with Unity 2022.3.62f3 and its scripts were compiled with Unity 2022.3.55f1.", StringComparison.Ordinal))).IsTrue();
		}
	}

	[Test]
	public async Task AFileThatSomebodyChangedIsLeftAlone()
	{
		using ExportedGame game = await ExportedGame.Create();
		game.Write(ExportedGame.DoorFile, game.Read(ExportedGame.DoorFile) + "// mine\n");
		Dictionary<string, string> content = game.Content;
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1");

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.ErrorsLeft);
			await Assert.That(result.Notes.Single()).Contains(ExportedGame.DoorFile);
			await Assert.That(game.Content).IsEquivalentTo(content);
		}
	}

	[Test]
	public async Task AProjectFromOtherSettingsIsNotRepaired()
	{
		using ExportedGame game = await ExportedGame.Create();
		foreach (string file in (string[])[ExportedGame.DoorFile, ExportedGame.GateFile])
		{
			game.Write(file, game.Read(file) + "// other\n");
		}

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(result.Message).Contains("exported with other settings, or from another game");
			await Assert.That(Directory.EnumerateFileSystemEntries(game.RepairFolder)).IsEmpty();
		}
	}

	[Test]
	public async Task ASecondRepairStartsFromWhatTheExportWrote()
	{
		using ExportedGame game = await ExportedGame.Create();
		string before = game.Read(ExportedGame.DoorFile);
		game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.Call("First", "CS1", "First")]);
		string first = game.Read(ExportedGame.DoorFile);

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.Call("Second", "CS1", "Second")]);
		string second = game.Read(ExportedGame.DoorFile);
		string kept = await File.ReadAllTextAsync(Path.Combine(game.RepairFolder, "Before", ExportedGame.DoorFile));
		game.Repair(new FakeCompiler(), []);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsEqualTo(before.Replace("speed++;", "First();"));
			await Assert.That(result.ErrorsBefore).IsEqualTo(1);
			await Assert.That(second).IsEqualTo(before.Replace("speed++;", "Second();"));
			await Assert.That(kept).IsEqualTo(before);
			await Assert.That(game.Read(ExportedGame.DoorFile)).IsEqualTo(before).Because("the third repair had nothing to repair");
			await Assert.That(File.Exists(Path.Combine(game.RepairFolder, "Before", ExportedGame.DoorFile))).IsFalse();
		}
	}

	[Test]
	public async Task AnAttributeOfTheAssemblyBecomesAComment()
	{
		using ExportedGame game = await ExportedGame.Create();
		string before = game.Read(ExportedGame.AttributeFile);
		string line = before.Split('\n').First(l => l.StartsWith("[assembly:", StringComparison.Ordinal)).Trim();

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError(line, "CS7", "AssemblyInfo.cs", text => !text.Contains($"// {line}")), [FakeRepair.EmptyBody()]);

		RepairedPlace change = result.Changes.Single();
		string text = game.Read(ExportedGame.AttributeFile);
		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(change.Effect).IsEqualTo(RepairEffect.RemovesPart);
			await Assert.That(text).Contains($"// The project does not compile with this line: CS7: There is '{line}'");
			await Assert.That(text.Split('\n').Count(l => !l.StartsWith("//", StringComparison.Ordinal))).IsEqualTo(before.Split('\n').Length - 1).Because("only this line became a comment");
		}
	}

	/// <summary>
	/// The export writes nothing but attributes into that file, so everything else comes from somebody who relies on it.
	/// </summary>
	[Test]
	public async Task OwnCodeBesideTheAttributesOfTheAssemblyIsLeftAlone()
	{
		using ExportedGame game = await ExportedGame.Create();
		string text = $"{game.Read(ExportedGame.AttributeFile)}\nstatic class Mine\n{{\n\tpublic static bool IsAllowed() {{ return Rules.Yes; }}\n}}\n";
		game.Write(ExportedGame.AttributeFile, text);

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("return Rules.Yes", "CS103", "AssemblyInfo.cs"), [FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(game.Read(ExportedGame.AttributeFile)).IsEqualTo(text);
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.ErrorsLeft);
			await Assert.That(result.Notes.Single(note => note.Contains("AssemblyInfo.cs", StringComparison.Ordinal))).Contains("were left alone");
		}
	}

	/// <summary>
	/// Two programs would mix their files, so the second one does nothing at all.
	/// </summary>
	[Test]
	public async Task OnlyOneProgramRepairsAProject()
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;
		string work = Path.Combine(game.RepairFolder, "Work", "file.txt");
		Directory.CreateDirectory(Path.GetDirectoryName(work)!);
		await File.WriteAllTextAsync(work, "of the other program");
		ProjectRepairResult result;
		string gate = Path.Combine(game.RepairFolder, "Running.lock");
		await using (FileStream other = new(gate, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
		{
			result = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.EmptyBody()]);
		}
		bool hasWork = File.Exists(work);

		ProjectRepairResult next = game.Repair(new FakeCompiler().WithError("speed++", "CS1"), [FakeRepair.EmptyBody()]);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(result.Message).StartsWith("Another program repairs this project right now");
			await Assert.That(hasWork).IsTrue().Because("these are the files of the other program");
			await Assert.That(next.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(File.Exists(gate)).IsFalse();
			await Assert.That(game.Content).IsNotEquivalentTo(content);
		}
	}

	[Test]
	[Arguments("compile 1")]
	[Arguments("compile 2")]
	[Arguments("repair")]
	[Arguments("libraries")]
	[Arguments("compare")]
	[Arguments("save")]
	public async Task ACancelLeavesTheProjectAsItWas(string phase)
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;
		using ExportControl control = new();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1");
		compiler.BeforeCompilation = number => CancelIn($"compile {number}");
		FakeRepair repair = FakeRepair.Call("First", "CS1", "First");
		FakeRepair cancels = new("First", RepairLevel.Spelling, "CS1", place =>
		{
			CancelIn("repair");
			return repair.TryRepair(place);
		});
		CallbackUnity unity = new(() => CancelIn("libraries"));
		CallbackCheck check = new(() => CancelIn("compare"), () => CancelIn("save"));

		await Assert.That(() => game.Repair((files, folder) =>
		{
			compiler.Open(files, folder);
			return compiler;
		}, [cancels], check, unity, control)).Throws<OperationCanceledException>();

		using (Assert.Multiple())
		{
			await Assert.That(game.Content).IsEquivalentTo(content);
			await Assert.That(Directory.EnumerateFileSystemEntries(game.RepairFolder)).IsEmpty();
		}

		void CancelIn(string name)
		{
			if (name == phase)
			{
				control.Cancel();
			}
		}
	}

	[Test]
	public async Task WhenTheComparisonFailsTheReportSaysSo()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCheck check = new();
		check.Failure = new InvalidOperationException("A mistake in the comparison.");

		ProjectRepairResult result = game.Repair(new FakeCompiler().WithError("speed++", "CS1").WithError("speed--", "CS2"), [FakeRepair.Call("First", "CS1", "First"), FakeRepair.EmptyBody()], check);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.Compiles);
			await Assert.That(result.Message).Contains("Nothing was compared with the code before the repair");
			await Assert.That(result.Logic).IsEqualTo(RepairLogic.Nothing with { RepairedOnlyCompiled = 1, Emptied = 1 });
		}
	}

	/// <summary>
	/// Unity makes an assembly of its own out of the scripts in a folder with the name Editor.
	/// </summary>
	[Test]
	public async Task AnAssemblyThatTheGameDoesNotHaveDoesNotStopTheComparison()
	{
		using ExportedGame game = await ExportedGame.Create();
		Directory.CreateDirectory(Path.Combine(game.ProjectPath, "Assets", "Scripts", "Assembly-CSharp-Editor"));
		game.Write("Assets/Scripts/Assembly-CSharp-Editor/Tool.cs", "class Tool { }");
		FakeCheck check = new();

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [], check);

		using (Assert.Multiple())
		{
			await Assert.That(check.Questions.Select(question => question.Assembly)).IsEquivalentTo(["Assembly-CSharp"]);
			await Assert.That(result.Logic.UntouchedSame).IsGreaterThan(8);
			await Assert.That(result.Message).DoesNotContain("Nothing was compared");
		}
	}

	[Test]
	public async Task EveryMethodIsCountedOnce()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("speed--", "CS2").WithError("return 40", "CS1", "Gate.cs").WithError("return 50", "CS1", "Gate.cs");
		FakeCheck check = new FakeCheck().With("Width", "", LogicResult.NotComparable).With("Height", "", LogicResult.SameWhereCompared).With("Count", "", LogicResult.NotComparable);

		ProjectRepairResult result = game.Repair(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.EmptyBody()], check);

		RepairLogic logic = result.Logic;
		int methods = game.Loaded.Data.AssemblyManager.GetAssemblies().First(a => a.Name == "Assembly-CSharp").Modules.SelectMany(m => m.GetAllTypes()).Sum(t => t.Methods.Count);
		int all = logic.UntouchedSame + logic.UntouchedSameWhereCompared + logic.UntouchedNotComparable + logic.UntouchedDifferent + logic.RepairedSame + logic.RepairedSameWhereCompared + logic.RepairedOnlyCompiled + logic.RepairedNotCompared + logic.Emptied + logic.Removed + logic.EmptyBefore;
		using (Assert.Multiple())
		{
			await Assert.That(all).IsEqualTo(methods);
			await Assert.That((logic.RepairedSame, logic.RepairedOnlyCompiled, logic.RepairedSameWhereCompared, logic.UntouchedNotComparable, logic.Emptied)).IsEqualTo((1, 1, 1, 1, 1));
			await Assert.That(result.Changes.Count(change => change.Effect is RepairEffect.EmptiesBody)).IsEqualTo(1);
			await Assert.That(result.Assemblies.Single()).IsEqualTo(new RepairedAssembly("Assembly-CSharp", true, 4, 0, 2));
		}
	}

	[Test]
	public async Task UnityIsAskedAgainAfterItsErrorsWereRepaired()
	{
		using ExportedGame game = await ExportedGame.Create();
		CompilerMessage error = new(ExportedGame.GateFile, 7, 4, "CS3", "Only Unity finds this.");
		FakeUnity unity = new(new UnityProofResult(UnityProofState.Refused, null, [error], [], null), new UnityProofResult(UnityProofState.Accepted, null, [], [], null));

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [FakeRepair.Call("Gate", "CS3", "Gate2")], null, unity);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.CompilesInUnity);
			await Assert.That(result.Unity.State).IsEqualTo(UnityProofState.Accepted);
			await Assert.That(result.Changes.Single().CompilerMessage).IsEqualTo("Only Unity finds this.");
			await Assert.That(unity.Starts).IsEqualTo(2);
		}
	}

	[Test]
	public async Task PackagesAreRepairedWhenUnityHasFetchedThem()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", text: "'Text' does not exist in Unity.Fonts");
		compiler.Packages.Add("Unity.Fonts");
		CompilerMessage error = new(ExportedGame.DoorFile, 1, 1, "CS1", "'Text' does not exist in Unity.Fonts");
		FakeUnity unity = new(new UnityProofResult(UnityProofState.Refused, null, [error], [], Path.Combine(game.RepairFolder, "Unity")), new UnityProofResult(UnityProofState.Accepted, null, [], [], null));

		ProjectRepairResult without = game.Repair(compiler, [FakeRepair.EmptyBody()]);
		ProjectRepairResult with = game.Repair(compiler, [FakeRepair.EmptyBody()], null, unity);

		using (Assert.Multiple())
		{
			await Assert.That(without.Outcome).IsEqualTo(ProjectRepairOutcome.ErrorsLeft);
			await Assert.That(without.Notes.Single()).StartsWith("1 error has to do with packages that only Unity can fetch (Unity.Fonts).");
			await Assert.That(with.Outcome).IsEqualTo(ProjectRepairOutcome.CompilesInUnity);
			await Assert.That(with.Logic.Emptied).IsEqualTo(1);
			await Assert.That(compiler.UsedUnityResults).IsTrue();
		}
	}

	[Test]
	public async Task ALibraryThatUnityRefusesIsAResultWithoutUnity()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeUnity unity = new();
		unity.Refusals.Add("Broken.dll has an attribute that Unity cannot read.");

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [], null, unity);

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.RefusedByUnity);
			await Assert.That(result.Message).Contains("Broken.dll has an attribute that Unity cannot read.");
			await Assert.That(unity.Starts).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ALibraryThatOnlyLooksWrongIsANote()
	{
		using ExportedGame game = await ExportedGame.Create();
		FakeUnity unity = new(new UnityProofResult(UnityProofState.Accepted, null, [], [], null)) { LibraryNotes = ["Old.dll needs Gone.dll, which is not in the project."] };

		ProjectRepairResult result = game.Repair(new FakeCompiler(), [], null, unity);

		await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.CompilesInUnity);
		await Assert.That(result.Notes).Contains("Old.dll needs Gone.dll, which is not in the project.");
	}

	[Test]
	public async Task WithoutAnEditorNothingHappens()
	{
		using ExportedGame game = await ExportedGame.Create();
		ProjectRepairParts parts = ProjectRepairParts.Default with { FindEditor = (version, path) => new(null, false, $"Unity {version} is not installed.", []) };

		ProjectRepairResult result = new ProjectRepairer(game.Loaded.Data, game.Loaded.Settings) { Parts = parts }.Repair(new ProjectRepairOptions(game.Folder, null, false));

		await Assert.That((result.Outcome, result.Message)).IsEqualTo((ProjectRepairOutcome.NotRun, "Unity 2022.3.62f3 is not installed."));
		await Assert.That(Directory.Exists(game.RepairFolder)).IsFalse();
	}

	[Test]
	public async Task AFailureIsAResultWithoutPaths()
	{
		using ExportedGame game = await ExportedGame.Create();
		Dictionary<string, string> content = game.Content;

		ProjectRepairResult result = game.Repair((files, folder) => throw new InvalidOperationException($"No compiler for {files.ProjectPath}{Path.DirectorySeparatorChar}Assets."), [], new FakeCheck());
		ProjectRepairResult wrongFolder = new ProjectRepairer(game.Loaded.Data, game.Loaded.Settings).Repair(new ProjectRepairOptions(game.RepairFolder, null, false));

		using (Assert.Multiple())
		{
			await Assert.That(result.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(result.Message).IsEqualTo("The repair failed, and the project is as before: No compiler for Assets.");
			await Assert.That(wrongFolder.Outcome).IsEqualTo(ProjectRepairOutcome.NotRun);
			await Assert.That(wrongFolder.Message).StartsWith("This folder is no export");
			await Assert.That(game.Content).IsEquivalentTo(content);
			await Assert.That(result.Errors).IsEquivalentTo(NoErrors);
		}
	}

	/// <summary>
	/// A repair of a declaration that says it changed a method.
	/// </summary>
	private static FakeRepair PublicField(string method)
	{
		return new FakeRepair("PublicField", RepairLevel.Declaration, "CS5", place =>
		{
			if (place.Member is not FieldDeclaration field)
			{
				return null;
			}
			field.Modifiers = Modifiers.Public;
			IField symbol = (IField)field.GetSymbol()!;
			return new RepairChange(RepairEffect.SameCode, "The field is public.", [symbol.DeclaringTypeDefinition!.Methods.Single(m => m.Name == method)]);
		});
	}

	private sealed class CallbackUnity(Action checking) : IUnityProof
	{
		public IReadOnlyList<string> CheckLibraries(ExportControl? control)
		{
			checking.Invoke();
			return [];
		}

		public UnityProofResult Run(ScriptProject project, ExportControl? control) => throw new InvalidOperationException("Unity was started.");
	}

	private sealed class CallbackCheck(Action comparing, Action compared) : ILogicCheck
	{
		public IReadOnlyList<MethodLogic> Check(IReadOnlyList<LogicQuestion> assemblies, ExportControl? control)
		{
			comparing.Invoke();
			control?.Checkpoint();
			compared.Invoke();
			return [];
		}
	}
}
