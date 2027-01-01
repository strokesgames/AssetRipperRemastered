using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// The verdicts about the methods of a repaired export.
/// </summary>
internal class RepairComparisonTests
{
	private const string Source = """
		using System;
		using System.Collections.Generic;
		public class Unit
		{
			public int health;
			public int Heal(int amount) { health += amount; return health; }
			public int Count(List<int> values) { int limit = health; return values.FindAll(v => v > limit).Count; }
			public Func<int, int> Twice() { return v => v * 2; }
			public IEnumerable<int> Steps(int count) { for (int i = 0; i < count; i++) { yield return i + health; } }
			public int Choose(bool first) { if (first) { return health; } return 7; }
		}
		""";

	[Test]
	public async Task TheSameSourceHasTheSameInstructions()
	{
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, Source);

		await Assert.That(comparison.Results.Select(r => r.Verdict).Distinct()).IsEquivalentTo([RepairVerdict.SameInstructions]);
	}

	/// <summary>
	/// The names of what the compiler makes have numbers, which depend on the place of the method in its type.
	/// </summary>
	[Test]
	public async Task OtherNumbersInTheNamesOfTheCompilerDoNotMatter()
	{
		string moved = Source.Replace("	public int health;\n", "	public int health;\n	public Func<int> First() { int start = health; return () => start; }\n	public IEnumerable<int> Second() { yield return 1; }\n", StringComparison.Ordinal);
		await Assert.That(moved).IsNotEqualTo(Source).Because("otherwise this test shows nothing");

		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, moved);

		using (Assert.Multiple())
		{
			await Assert.That(comparison.GeneratedNames.Pairs.Count).IsGreaterThan(0);
			await Assert.That(comparison.Results.Where(r => r.Verdict is not RepairVerdict.SameInstructions)).IsEmpty();
		}
	}

	/// <summary>
	/// An obfuscator gives a lambda expression a name that C# can say, so the export has it as a method and as a lambda expression.
	/// </summary>
	[Test]
	[Arguments("v => v * 2", RepairVerdict.SameInstructions)]
	[Arguments("v => v * 3", RepairVerdict.Different)]
	public async Task AnObfuscatedLambdaExpressionBelongsToTheOneInTheSource(string lambda, RepairVerdict expected)
	{
		const string Hidden = """
			using System;
			using System.Runtime.CompilerServices;
			public class Unit
			{
				public int rate;
				public Func<int, int> Twice() { return new Func<int, int>(ABCDEF); }
				[CompilerGenerated] private int ABCDEF(int v) { return v * rate * 2; }
			}
			""";
		string shown = Hidden.Replace("new Func<int, int>(ABCDEF)", lambda.Replace("v *", "v * rate *", StringComparison.Ordinal), StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Hidden, null, shown);

		using (Assert.Multiple())
		{
			await Assert.That(RepairSample.Find(comparison, "Twice").Verdict).IsEqualTo(RepairVerdict.SameInstructions);
			await Assert.That(RepairSample.Find(comparison, "ABCDEF").Verdict).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// The linker of a game keeps one of two methods with the same code. The source has the lambda expression twice then.
	/// </summary>
	[Test]
	[Arguments("v => v * rate", RepairVerdict.SameInstructions)]
	[Arguments("v => v + rate", RepairVerdict.Different)]
	public async Task ACopyOfALambdaExpressionCountsAsTheSame(string second, RepairVerdict expected)
	{
		const string Folded = """
			using System;
			using System.Runtime.CompilerServices;
			public class Unit
			{
				public int rate;
				public Func<int, int> First() { return new Func<int, int>(ABCDEF); }
				public Func<int, int> Second() { return new Func<int, int>(ABCDEF); }
				[CompilerGenerated] private int ABCDEF(int v) { return v * rate; }
			}
			""";
		string shown = Folded.Replace("First() { return new Func<int, int>(ABCDEF); }", "First() { return v => v * rate; }", StringComparison.Ordinal)
			.Replace("Second() { return new Func<int, int>(ABCDEF); }", $"Second() {{ return {second}; }}", StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Folded, null, shown);

		using (Assert.Multiple())
		{
			await Assert.That(RepairSample.Find(comparison, "First").Verdict).IsEqualTo(RepairVerdict.SameInstructions);
			await Assert.That(RepairSample.Find(comparison, "Second").Verdict).IsEqualTo(expected);
		}
	}

	/// <summary>
	/// An export renames members of obfuscated games, and adds some.
	/// </summary>
	[Test]
	public async Task NamesOfTheExportAreFollowed()
	{
		string exported = Source.Replace("health", "Health", StringComparison.Ordinal).Replace("Heal(", "Restore(", StringComparison.Ordinal)
			.Replace("public int Choose(", "public int Extra() { return 1; }\n	public int Choose(", StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, exported, exported);

		using (Assert.Multiple())
		{
			await Assert.That(comparison.Names.Problems).IsEmpty();
			await Assert.That(comparison.Names.Added.Select(m => m.Name!.Value)).IsEquivalentTo(["Extra"]);
			await Assert.That(RepairSample.Find(comparison, "Restore")).IsEqualTo(new MethodResult(RepairSample.Name, "System.Int32 Unit::Restore(System.Int32)", "System.Int32 Unit::Heal(System.Int32)", RepairVerdict.SameInstructions, null));
			await Assert.That(comparison.Results.Where(r => r.Verdict is not RepairVerdict.SameInstructions)).IsEmpty();
		}
	}

	[Test]
	[Arguments("health += amount; return health;", "health = amount + health; return health;", RepairVerdict.ProvenEqual)]
	[Arguments("health += amount; return health;", "health -= amount; return health;", RepairVerdict.Different)]
	[Arguments("health += amount; return health;", "return 0;", RepairVerdict.Different)]
	[Arguments("v => v * 2", "v => v * 3", RepairVerdict.Different)]
	public async Task AChangedBodyIsJudgedByWhatItDoes(string before, string after, RepairVerdict expected)
	{
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, Source.Replace(before, after, StringComparison.Ordinal));

		await Assert.That(comparison.Results.Select(r => r.Verdict).Where(v => v is not RepairVerdict.SameInstructions)).IsEquivalentTo([expected]);
	}

	/// <summary>
	/// The reason of a repair does not hide that a method was lost without a word.
	/// </summary>
	[Test]
	[Arguments(null, RepairVerdict.Lost)]
	[Arguments(RepairEffect.SameCode, RepairVerdict.Lost)]
	[Arguments(RepairEffect.RemovesPart, RepairVerdict.Lost)]
	[Arguments(RepairEffect.RemovesMember, RepairVerdict.RemovedByRepair)]
	public async Task AMissingMethodHasToBeInTheReport(RepairEffect? effect, RepairVerdict expected)
	{
		string removed = Source.Replace("	public int Choose(bool first) { if (first) { return health; } return 7; }\n", "", StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, removed, effect is { } reported ? [RepairSample.CreateChange(reported, "CS0246", "System.Int32 Unit::Choose(System.Boolean)")] : []);

		await Assert.That(RepairSample.Find(comparison, "Choose").Verdict).IsEqualTo(expected);
	}

	[Test]
	public async Task AnEmptiedMethodInTheReportCountsAsReplaced()
	{
		string emptied = Source.Replace("if (first) { return health; } return 7;", "return 0;", StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, emptied, [RepairSample.CreateChange(RepairEffect.EmptiesBody, "CS0570", "System.Int32 Unit::Choose(System.Boolean)")]);

		MethodResult result = RepairSample.Find(comparison, "Choose");
		using (Assert.Multiple())
		{
			await Assert.That(result.Verdict).IsEqualTo(RepairVerdict.ReplacedByRepair);
			await Assert.That(result.Detail).IsEqualTo("CS0570");
		}
	}

	/// <summary>
	/// A stub returns zero before and after the repair. That says nothing about the game.
	/// </summary>
	[Test]
	public async Task AStubFromBeforeNeverCountsAsEqual()
	{
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Source, null, Source, stubs: ["Heal"]);

		await Assert.That(RepairSample.Find(comparison, "Heal").Verdict).IsEqualTo(RepairVerdict.StubBefore);
	}

	/// <summary>
	/// None of these changes touches the body of another method, but each of them changes what a call does.
	/// </summary>
	[Test]
	[Arguments("	public override int Speed() { return 2; }\n", "", "reaches Unit::Speed() instead of Tank::Speed()")]
	[Arguments("public override int Speed()", "public new virtual int Speed()", "reaches Unit::Speed() instead of Tank::Speed()")]
	[Arguments("int IFast.Boost() { return 3; }", "int Boost() { return 3; }", "reaches Unit::Boost() instead of Tank::IFast.Boost()")]
	[Arguments("const int Wheels = 4;", "const int Wheels = 6;", "has another value")]
	[Arguments("const string Name = \"\";", "const string Name = \"x\";", "has another value")]
	[Arguments("public int Boost() { return 1; } }", "public int Boost() { return 1; } int IFast.Boost() { throw new System.NotImplementedException(); } }", "a call of IFast::Boost() on Unit reaches Unit::IFast.Boost() instead of Unit::Boost()")]
	[Arguments("override", "override", null)]
	public async Task ADeclarationThatChangesACallIsNoticed(string before, string after, string? expected)
	{
		const string Tanks = """
			public interface IFast { int Boost(); }
			public class Unit : IFast { public virtual int Speed() { return 1; } public int Boost() { return 1; } }
			public class Tank : Unit, IFast
			{
				public const int Wheels = 4;
				public const string Name = "";
				public override int Speed() { return 2; }
				int IFast.Boost() { return 3; }
			}
			""";
		string changed = Tanks.Replace(before, after, StringComparison.Ordinal);
		using RepairSample sample = new();
		RepairComparison comparison = await sample.Compare(Tanks, null, changed);

		DeclarationComparison declarations = new(comparison.Recovered.Model, comparison.Compiled.Model, new HashSet<string> { RepairSample.Name }, comparison.IsInList);
		declarations.Compare(comparison.Recovered.Modules.Single(m => m.Assembly!.Name == RepairSample.Name));

		using (Assert.Multiple())
		{
			await Assert.That(changed == Tanks).IsEqualTo(expected is null);
			await Assert.That(declarations.Calls).IsGreaterThan(0);
			await Assert.That(declarations.Differences.Count).IsEqualTo(expected is null ? 0 : 1).Because(string.Join("; ", declarations.Differences));
			await Assert.That(string.Join("; ", declarations.Differences)).Contains(expected ?? "");
		}
	}

	/// <summary>
	/// The gate reads the same file as everybody else.
	/// </summary>
	[Test]
	public async Task TheListComesFromTheReportOfTheRepair()
	{
		const string Choose = "System.Int32 Unit::Choose(System.Boolean)";
		const string Heal = "System.Void Unit::Heal(System.Int32)";
		ProjectRepairResult result = ProjectRepairResult.NotRun("") with
		{
			Changes = [RepairSample.CreateChange(RepairEffect.RemovesMember, "CS0246", Choose), RepairSample.CreateChange(RepairEffect.EmptiesBody, "CS0570", Choose), RepairSample.CreateChange(RepairEffect.SameCode, "CS0104", Heal)],
		};
		string path = Path.Combine(Path.GetTempPath(), $"{nameof(RepairList)}_{Guid.NewGuid():N}.json");
		try
		{
			await File.WriteAllTextAsync(path, result.ToJson());
			RepairList list = RepairList.Read(path);
			using (Assert.Multiple())
			{
				await Assert.That(list.Count).IsEqualTo(1);
				await Assert.That(list.Find(RepairSample.Name, Choose, out string reason)).IsEqualTo(RepairVerdict.RemovedByRepair);
				await Assert.That(reason).IsEqualTo("CS0246");
				await Assert.That(list.Find(RepairSample.Name, Heal, out _)).IsNull();
				await Assert.That(list.Unused).IsEmpty();
			}
			await File.WriteAllTextAsync(path, (result with { Format = ProjectRepairResult.CurrentFormat + 1 }).ToJson());
			await Assert.That(() => RepairList.Read(path)).Throws<InvalidDataException>();
		}
		finally
		{
			File.Delete(path);
		}
	}
}
