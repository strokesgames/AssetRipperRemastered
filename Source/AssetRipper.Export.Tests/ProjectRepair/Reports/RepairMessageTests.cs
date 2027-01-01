using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Reports;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.Tests.ProjectRepair.Reports;

/// <summary>
/// Tests the texts that people read: <see cref="RepairMessage"/>, <see cref="RepairReportWriter"/> and <see cref="PathCleaner"/>.
/// </summary>
internal class RepairMessageTests
{
	private static readonly RepairedPlace Change = new("Lib", "Assets/Scripts/Lib/A.cs", "Get<T>(int)", ["T Lib.A::Get(System.Int32)"], "EmptyBody", RepairEffect.EmptiesBody, "CS0103", "The name 'x' does not exist", "The body was replaced by an empty one.", "No other repair knows CS0103.", null);

	private static readonly ProjectRepairResult Result = new(1, ProjectRepairOutcome.Compiles, "", "2019.4.26f1", "2020.3.48f1", true, 3, 41, 26, 0,
		[new RepairedAssembly("Lib", true, 26, 0, 1)], RepairLogic.Nothing with { Emptied = 1, RepairedSame = 2 }, [Change], [], RepairUnity.NotAsked, [], [], []);

	[Test]
	public async Task TheMessageSaysWhatWasLostAndWhichEditorItWas()
	{
		await Assert.That(RepairMessage.Create(Result, true)).IsEqualTo("The scripts compile with the compiler of Unity 2020.3.48f1. Unity itself was not asked. This is not the version of the game (2019.4.26f1), so errors can appear that the right version does not have. 26 errors were repaired, 1 method had to be emptied. The other repaired methods are proven to do the same as before.");
	}

	/// <summary>
	/// The page only shows the message, so everything that is gone or not known has to be in it.
	/// </summary>
	[Test]
	public async Task TheMessageCountsAttributesAndFirstValuesToo()
	{
		RepairedPlace attribute = Change with { Effect = RepairEffect.RemovesPart, Methods = [] };
		ProjectRepairResult attributes = Result with { Logic = RepairLogic.Nothing, Changes = [attribute, attribute] };
		ProjectRepairResult values = Result with { Logic = RepairLogic.Nothing with { WithoutFirstValue = 1 }, Changes = [Change with { Effect = RepairEffect.RemovesPart }] };

		using (Assert.Multiple())
		{
			await Assert.That(RepairMessage.Create(attributes, true)).Contains("26 errors were repaired, 2 attributes had to be taken out.").And.DoesNotContain("no code was lost");
			await Assert.That(RepairMessage.Create(values, true)).Contains("26 errors were repaired, 1 field does not get its first value any more.").And.DoesNotContain("no code was lost");
			await Assert.That(RepairReportWriter.CreateText(values)).Contains("- Constructors that do not give a field its first value any more: 1\n");
		}
	}

	[Test]
	public async Task TheMessageWarnsAboutMethodsThatLookDifferent()
	{
		ProjectRepairResult result = Result with
		{
			Logic = RepairLogic.Nothing with { RepairedSame = 3, RepairedSameWhereCompared = 1, UntouchedDifferent = 1, RepairedDifferent = 1 },
			DifferentMethods = [new ComparedMethod("Lib", "System.Void Lib.A::Run<T>()", "in state 0: \"returns 1\" instead of \"returns 2\""), new ComparedMethod("Lib", "System.Void Lib.A::Stop()", null)],
			UndecidedMethods = [new ComparedMethod("Lib", "System.Void Lib.A::Wait()", "too long")],
		};
		string text = RepairReportWriter.CreateText(result);

		using (Assert.Multiple())
		{
			await Assert.That(RepairMessage.Create(result, true)).Contains("Of the other repaired methods, 3 are proven to do the same as before, and 1 does the same everywhere they were compared.").And.Contains("Attention: 2 methods do something else than in the game, or the comparison did not understand them.");
			await Assert.That(RepairMessage.Create(result with { Changes = [] }, true)).Contains("Nothing was changed.").And.Contains("Attention: 2 methods");
			await Assert.That(text).Contains("- `System.Void Lib.A::Run<T>()` in `Lib`: in state 0: \"returns 1\" instead of \"returns 2\"\n").And.Contains("- `System.Void Lib.A::Stop()` in `Lib`: it is missing\n");
			await Assert.That(text).Contains("1 method that the comparison could not decide is in the list `undecided_methods` of `RepairReport.json`.");
		}
	}

	/// <summary>
	/// A difference that the comparison saw is never left out of the message, also if it could not decide in the end.
	/// </summary>
	[Test]
	public async Task TheMessageNamesADifferenceThatNobodyCouldFollow()
	{
		const string Detail = "returns with object 18.n = cb instead of n = ff966ccb, but the code of a call cannot be followed: a reference is used as a number";
		ProjectRepairResult one = Result with { Changes = [], Logic = RepairLogic.Nothing, UndecidedMethods = [new ComparedMethod("Lib", "System.Void Lib.A::Step(System.String)", Detail), new ComparedMethod("Lib", "System.Void Lib.A::Wait()", "too long")] };
		ProjectRepairResult two = one with { UndecidedMethods = [.. one.UndecidedMethods, new ComparedMethod("Lib", "System.Void Lib.A::Walk()", Detail)] };
		string text = RepairReportWriter.CreateText(one);

		using (Assert.Multiple())
		{
			await Assert.That(RepairMessage.Create(one, true)).EndsWith("Nothing was changed. Attention: in 1 method the comparison saw a difference, but could not follow the code behind a call, so it is not shown to do the same as in the game. The report lists it.");
			await Assert.That(RepairMessage.Create(two, true)).EndsWith("Attention: in 2 methods the comparison saw a difference, but could not follow the code behind a call, so they are not shown to do the same as in the game. The report lists them.");
			await Assert.That(RepairMessage.Create(one with { UndecidedMethods = [one.UndecidedMethods[1]] }, true)).EndsWith("Nothing was changed.");
			await Assert.That(text).Contains("## Methods with a difference that nobody could follow").And.Contains($"- `System.Void Lib.A::Step(System.String)` in `Lib`: {Detail}\n").And.DoesNotContain("- `System.Void Lib.A::Wait()`");
			await Assert.That(RepairReportWriter.CreateText(one with { UndecidedMethods = [one.UndecidedMethods[1]] })).DoesNotContain("nobody could follow");
		}
	}

	[Test]
	public async Task TheMessageNeverClaimsMoreThanWasChecked()
	{
		ProjectRepairResult onlyCompiled = Result with { Logic = Result.Logic with { RepairedOnlyCompiled = 2, RepairedSame = 0 }, Unity = new RepairUnity(UnityProofState.CouldNotCheck, "No license.", []) };

		using (Assert.Multiple())
		{
			await Assert.That(RepairMessage.Create(onlyCompiled, true)).Contains("2 repaired methods compile, but it is not shown that the code still does the same.").And.Contains("Unity itself could not check them: No license.").And.DoesNotContain("do the same as before");
			await Assert.That(RepairMessage.Create(Result, false)).Contains("Nothing was compared").And.DoesNotContain("do the same as before");
			await Assert.That(RepairMessage.Create(Result with { Outcome = ProjectRepairOutcome.CompilesInUnity }, true)).StartsWith("Unity 2020.3.48f1 opened a copy of the scripts and compiled all of them.");
			await Assert.That(RepairMessage.Create(Result with { Outcome = ProjectRepairOutcome.ErrorsLeft, ErrorsAfter = 1, Assemblies = [Result.Assemblies[0] with { Compiles = false }, Result.Assemblies[0]] }, true)).StartsWith("1 error is left in 1 assembly with the compiler of Unity 2020.3.48f1. The other 1 assembly compiles.").And.Contains("There were 26 errors before the repair, 1 method had to be emptied.").And.DoesNotContain("repaired, ");
		}
	}

	[Test]
	public async Task TheReportNamesTheReasonForEveryLoss()
	{
		string text = RepairReportWriter.CreateText(Result with { Errors = [new RepairError("Lib", "Assets/Scripts/Lib/B.cs", 3, 5, "CS1", "Line\none")], Notes = ["A note."] });

		using (Assert.Multiple())
		{
			await Assert.That(text).Contains("## What is gone\n\n`Assets/Scripts/Lib/A.cs`\n\n- `Get<T>(int)`: The body was replaced by an empty one. The compiler said CS0103: The name 'x' does not exist. Why nothing less: No other repair knows CS0103.\n");
			await Assert.That(text).Contains("- `Assets/Scripts/Lib/B.cs(3,5)`: CS1: Line one\n");
			await Assert.That(text).Contains("| Proven to do the same | 0 | 2 |\n");
			await Assert.That(text).Contains("- A note.\n");
			await Assert.That(text).Contains("Copy everything in the folder `Before`");
			await Assert.That(text).DoesNotContain("What was written in another way");
		}
	}

	/// <summary>
	/// A repair can also be for a method that has no error, only another meaning.
	/// </summary>
	[Test]
	public async Task ARepairWithoutAnErrorIsNotBlamedOnTheCompiler()
	{
		RepairedPlace exact = Change with { Repair = "ExtensionCall", Effect = RepairEffect.SameCode, Code = CompilerMessage.NoError, CompilerMessage = "It compiles, but not to what the game does.", Description = "The class is written.", WhyNotLess = null, Logic = LogicResult.Same };
		ProjectRepairResult result = Result with { IsOtherVersion = false, ErrorsBefore = 0, Logic = RepairLogic.Nothing with { RepairedSame = 1 }, Changes = [exact] };

		using (Assert.Multiple())
		{
			await Assert.That(RepairReportWriter.CreateText(result)).Contains("- `Get<T>(int)`: The class is written. It compiles, but not to what the game does. (proven to do the same)\n");
			await Assert.That(RepairMessage.Create(result, true)).Contains("1 place was written in another way, because the compiler understood something else than the game does, no code was lost.").And.DoesNotContain("error");
		}
	}

	[Test]
	public async Task LongListsAreCut()
	{
		await Assert.That(RepairMessage.List([.. Enumerable.Range(1, 22).Select(i => $"{i}")])).IsEqualTo("1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20 and 2 more");
	}

	[Test]
	public async Task FoldersOfThisComputerAreTakenOut()
	{
		string export = Path.Combine(Path.GetTempPath(), "SomeExport");
		string editor = Path.Combine(Path.GetTempPath(), "Editors", "2022.3.62f3");
		PathCleaner cleaner = PathCleaner.Create(export, editor);
		string file = Path.Combine(export, "ExportedProject", "Assets", "A.cs");
		string library = Path.Combine(editor, "Editor", "Data", "B.dll");

		using (Assert.Multiple())
		{
			await Assert.That(cleaner.Clean($"'{file}' uses '{library}'")).IsEqualTo($"'{Path.Combine("Assets", "A.cs")}' uses '{Path.Combine("Unity", "Editor", "Data", "B.dll")}'");
			await Assert.That(cleaner.Clean(file.Replace('\\', '/'))).IsEqualTo("Assets/A.cs");
			await Assert.That(cleaner.Clean(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "x"))).IsEqualTo(Path.Combine("~", "x"));
			await Assert.That(cleaner.Clean("The type 'A' is defined twice.")).IsEqualTo("The type 'A' is defined twice.");
		}
	}
}
