using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using ICSharpCode.Decompiler.CSharp.Syntax;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Tests the rounds of <see cref="RepairLoop"/> with a compiler and repairs that do what the test says.
/// </summary>
[NotInParallel(nameof(ExportedGame))]
internal class RepairLoopTests
{
	[Test]
	public async Task OnlyTheGentlestLevelIsUsedInOneRound()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("speed--", "CS2").WithError("return more + 7", "CS3");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.EmptyBody(), FakeRepair.Call("Declaration", "CS2", "Second", RepairLevel.Declaration), FakeRepair.Call("Spelling", "CS1", "First")], "One");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("One:Spelling One:Declaration One:EmptyBody");
			await Assert.That(string.Join(" ", fixture.Loop.Changes.Select(change => change.Round))).IsEqualTo("1 2 3");
			await Assert.That(fixture.Loop.Rounds).IsEqualTo(4);
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
			await Assert.That(fixture.Loop.Assemblies.FirstErrorCount).IsEqualTo(3);
		}
	}

	[Test]
	public async Task ARepairThatDoesNotHelpIsTakenBackAndTheNextOneIsTried()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", text: "Bad").WithError("First()", "CS1", text: "Bad").WithError("return more + 7", "CS3");
		FakeRepair first = FakeRepair.Call("First", "CS1", "First");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [first, FakeRepair.Call("Second", "CS1", "Second"), FakeRepair.Call("Other", "CS3", "Other")], "One");

		fixture.Loop.Run(null);

		string text = fixture.Read("One", "Door.cs");
		using (Assert.Multiple())
		{
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
			await Assert.That(fixture.Loop.Changes.Select(change => change.Repair)).IsEquivalentTo(["Second", "Other"]);
			await Assert.That(text).Contains("Second();");
			await Assert.That(text).Contains("Other();");
			await Assert.That(text).DoesNotContain("First();");
			await Assert.That(first.Uses).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ARepairThatLeadsToAnotherErrorIsTakenBackBeforeABodyIsLost()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("First()", "CS2");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.Call("Second", "CS1", "Second"), FakeRepair.EmptyBody()], "One");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("One:Second");
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task TheReasonForAnEmptiedBodyNamesWhatWasTried()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("First()", "CS2");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("First", "CS1", "First"), new FakeRepair("Never", RepairLevel.Spelling, "CS1", _ => null), FakeRepair.EmptyBody()], "One");

		fixture.Loop.Run(null);

		ScriptChange change = fixture.Loop.Changes.Single();
		using (Assert.Multiple())
		{
			await Assert.That(change.Repair).IsEqualTo("EmptyBody");
			await Assert.That(change.Message.Code).IsEqualTo("CS1");
			await Assert.That(change.WhyNotLess).IsEqualTo("First: it led to CS2. Never: does not fit here.");
			await Assert.That(change.Member).IsEqualTo("Open()");
		}
	}

	[Test]
	public async Task NothingIsTakenAwayWhileAnotherAssemblyStillHasAStandIn()
	{
		// The error in Upper only comes from the library that stands in for Lower.
		FakeCompiler compiler = new();
		compiler.WithReferences("Upper", "Lower").WithError("speed++", "CS1", "Lower/Game/Door.cs").WithError("return 40", "CS2", "Upper/Game/Gate.cs", _ => compiler.Compilations.Count == 1);
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.EmptyBody()], "Upper", "Lower");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("Lower:First");
			await Assert.That(string.Join(" ", compiler.Compilations)).IsEqualTo("Lower,Upper Lower Upper");
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task WhenAllAssembliesWaitTheOneWithTheFewestStandInsGoesOn()
	{
		FakeCompiler compiler = new FakeCompiler()
			.WithReferences("Upper", "Lower", "Middle")
			.WithReferences("Middle", "Lower")
			.WithError("class Door", "CS9", "Lower/Game/Door.cs")
			.WithError("speed++", "CS1", "Middle/Game/Door.cs")
			.WithError("speed++", "CS1", "Upper/Game/Door.cs");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.EmptyBody()], "Upper", "Middle", "Lower");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("Middle:EmptyBody Upper:EmptyBody");
			await Assert.That(fixture.Loop.Changes[0].Round).IsLessThan(fixture.Loop.Changes[1].Round);
			await Assert.That(fixture.Loop.Assemblies.Failing).IsEquivalentTo(["Lower"]);
		}
	}

	[Test]
	public async Task AnAssemblyThatIsNotRepairedGetsItsBodiesBack()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("class Gate", "CS9", "Gate.cs").WithError("return more + 7", "CS3");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("Spelling", "CS3", "Third"), FakeRepair.EmptyBody()], "One");

		fixture.Loop.Run(null);
		string emptied = fixture.Changes;
		bool found = fixture.Loop.GiveBack();
		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(emptied).IsEqualTo("One:Spelling One:EmptyBody");
			await Assert.That(found).IsTrue();
			await Assert.That(fixture.Changes).IsEqualTo("One:Spelling");
			await Assert.That(fixture.Read("One", "Door.cs")).Contains("speed++;").And.Contains("Third();");
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(2);
			await Assert.That(fixture.Loop.GiveBack()).IsFalse();
		}
	}

	[Test]
	public async Task ARepairThatFailsLeavesNothingBehind()
	{
		FakeRepair broken = new("Broken", RepairLevel.Spelling, "CS1", place =>
		{
			place.Script.Tree.Members.Clear();
			throw new InvalidOperationException("A mistake in a repair.");
		});
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("return more + 7", "CS3");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("Third", "CS3", "Third"), broken, FakeRepair.Call("Second", "CS1", "Second")], "One");
		string before = fixture.Read("One", "Door.cs");

		fixture.Loop.Run(null);

		await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
		await Assert.That(fixture.Read("One", "Door.cs")).IsEqualTo(before.Replace("speed++;", "Second();").Replace("return more + 7;", "Third();"));
	}

	[Test]
	public async Task AReferenceThatDoesNotHelpIsTakenBack()
	{
		const string Definition = "Assets/Scripts/One/One.asmdef";
		FakeRepair reference = new("Reference", RepairLevel.Reference, "CS1", place =>
		{
			place.Context.Files.WriteText(Definition, "changed");
			return new RepairChange(RepairEffect.SameCode, "A reference was added.", []);
		});
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [reference, FakeRepair.Call("Second", "CS1", "Second")], "One");
		await File.WriteAllTextAsync(Path.Combine(fixture.Files.ProjectPath, Definition), "exported");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("One:Second");
			await Assert.That(fixture.Files.ReadText(Definition)).IsEqualTo("exported");
			await Assert.That(fixture.Files.Changed).IsEquivalentTo([LoopFixture.GetPath("One", "Door.cs")]);
			await Assert.That(reference.Uses).IsEqualTo(1);
			await Assert.That(compiler.ProjectReads).IsEqualTo(2).Because("the definition changed twice");
		}
	}

	[Test]
	public async Task AUselessReferenceIsNotTriedAgainForEveryOtherError()
	{
		FakeRepair reference = new("Reference", RepairLevel.Reference, "CS1", place =>
		{
			if (place.Context.Files.Exists("Assets/csc.rsp"))
			{
				return null;
			}
			place.Context.Files.WriteText("Assets/csc.rsp", "changed");
			return new RepairChange(RepairEffect.SameCode, "A library was added.", []);
		});
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("speed--", "CS1").WithError("return 40", "CS1", "Gate.cs");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [reference, FakeRepair.Call("Second", "CS1", "Second")], "One");

		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Changes).IsEqualTo("One:Second One:Second One:Second");
			await Assert.That(fixture.Files.Exists("Assets/csc.rsp")).IsFalse();
			await Assert.That(fixture.Loop.Rounds).IsEqualTo(4).Because("the library is added, taken back, and then everything is repaired at once");
		}
	}

	[Test]
	public async Task ErrorsOfAPackageTakeNothingAway()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1", text: "'Text' does not exist in Unity.Fonts");
		compiler.Packages.Add("Unity.Fonts");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.EmptyBody()], "One");

		fixture.Loop.Run(null);
		int waiting = fixture.Loop.WaitingForPackages;
		string before = fixture.Changes;
		fixture.Loop.UseRealPackages();
		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(waiting).IsEqualTo(1);
			await Assert.That(before).IsEqualTo("");
			await Assert.That(fixture.Changes).IsEqualTo("One:EmptyBody");
		}
	}

	[Test]
	public async Task ASavedStateComesBackCompletely()
	{
		FakeCompiler compiler = new FakeCompiler().WithError("speed++", "CS1").WithError("return 40", "CS2", "Gate.cs");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.Call("Second", "CS1", "Second"), FakeRepair.Call("Gate", "CS2", "Third")], "One");
		fixture.Loop.Run(null);
		string text = fixture.Read("One", "Door.cs");
		LoopState state = fixture.Loop.Save();

		fixture.Loop.TakeBack(fixture.Loop.Changes.First(change => change.Repair == "First"));
		fixture.Loop.Run(null);
		string changed = fixture.Read("One", "Door.cs");
		fixture.Loop.Restore(state);
		fixture.Loop.Run(null);

		using (Assert.Multiple())
		{
			await Assert.That(changed).Contains("Second();").And.DoesNotContain("First();");
			await Assert.That(fixture.Read("One", "Door.cs")).IsEqualTo(text);
			await Assert.That(fixture.Changes).IsEqualTo("One:First One:Gate");
			await Assert.That(fixture.Loop.Assemblies.ErrorCount).IsEqualTo(0);
		}
	}

	[Test]
	public async Task AnAssemblyThatWasBuiltWithAnOlderVersionIsBuiltAgainAtTheEnd()
	{
		FakeCompiler compiler = new FakeCompiler().WithReferences("Upper", "Lower").WithError("speed++", "CS1", "Lower/Game/Door.cs");
		using LoopFixture fixture = await LoopFixture.Create(compiler, [FakeRepair.Call("First", "CS1", "First"), FakeRepair.Call("Second", "CS1", "Second")], "Upper", "Lower");
		fixture.Loop.Run(null);
		int compilations = compiler.Compilations.Count;

		fixture.Loop.TakeBack(fixture.Loop.Changes.Single());
		fixture.Loop.Run(null);

		await Assert.That(string.Join(" ", compiler.Compilations.Skip(compilations))).IsEqualTo("Lower Lower Upper");
	}

	[Test]
	public async Task ARepairedPlaceIsStillTheSameAfterTheTreeWasCopied()
	{
		BlockStatement body = new([new ExpressionStatement(new IdentifierExpression("a")), new ExpressionStatement(new IdentifierExpression("b"))]);
		PlaceMark first = PlaceMark.Of(body.Statements.First());
		BlockStatement copy = (BlockStatement)body.Clone();

		await Assert.That(PlaceMark.Of(copy.Statements.First())).IsSameReferenceAs(first);
		await Assert.That(PlaceMark.Of(copy.Statements.Last())).IsNotSameReferenceAs(first);
	}
}
