using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that IL with a small mistake is rejected.
/// </summary>
internal class BodyMutationTests
{
	/// <summary>
	/// The changes that make no difference, each with its reason.
	/// </summary>
	public static readonly Dictionary<string, string> Harmless = new(StringComparer.Ordinal)
	{
		["Attack: exchange 0"] = "both instructions are ldarg.1",
		["Tick: 2 call Unit.SetHealth -> callvirt Unit.SetHealth"] = "this is not null and the method is not virtual",
		["Narrow: exchange 0"] = "the order of the operands of an addition does not matter",
		["Narrow: exchange 2"] = "the return value is cut to 16 bits anyway",
		["Narrow: remove 3"] = "the return value is cut to 16 bits anyway",
		["Narrow: repeat 3"] = "the second conversion changes nothing",
		["Narrow: 3 conv.i2 -> conv.u2"] = "the return value is cut to 16 bits anyway",
		["Narrow: 3 conv.i2 -> conv.i4"] = "the return value is cut to 16 bits anyway",
		["Scale: exchange 0"] = "the order of the operands of a product does not matter",
		["Heal: 8 callvirt Unit.SetHealth -> call Unit.SetHealth"] = "the object was checked before",
		["Recruit: 3 callvirt Unit.SetHealth -> call Unit.SetHealth"] = "a new object is not null",
		["Shift: exchange 1"] = "the second address of the local can also be loaded before the local is cleared",
		["Place: exchange 8"] = "both instructions are ldarg.0",
		["Place: 11 callvirt Unit.MoveTo -> call Unit.MoveTo"] = "the object was checked before",
		["TickIfAny: 1 brfalse.s 5 -> brfalse.s 4"] = "both targets are ret",
		["TickIfAny: exchange 4"] = "both instructions are ret",
		["Sum: exchange 1"] = "both locals start with 0",
		["Sum: exchange 7"] = "the order of the operands of an addition does not matter",
		["Sum: exchange 11"] = "the order of the operands of an addition does not matter",
		["Fibonacci: exchange 10"] = "the order of the operands of an addition does not matter",
		["Fibonacci: exchange 15"] = "the order of the operands of an addition does not matter",
		["Digits: exchange 4"] = "the order of the operands of an addition does not matter",
		["Drain: remove 0"] = "nothing is removed, and the loop can start at the first instruction",
		["Drain: repeat 0"] = "nothing is repeated",
		["Pairs: exchange 1"] = "both locals start with 0",
		["Pairs: exchange 12"] = "the order of the operands of an addition does not matter",
		["Pairs: exchange 16"] = "the order of the operands of an addition does not matter",
		["Pairs: exchange 21"] = "the order of the operands of an addition does not matter",
		["Finish: 7 callvirt Unit.SetHealth -> call Unit.SetHealth"] = "the object was checked before",
		["Finish: exchange 9"] = "both instructions are ldarg.0",
		["Finish: 14 callvirt Unit.SetHealth -> call Unit.SetHealth"] = "the object was checked before",
		["Clamp: exchange 5"] = "the instruction that does nothing comes before the branch",
		["Clamp: remove 6"] = "nothing is removed",
		["Clamp: repeat 6"] = "nothing is repeated",
		["Clamp: exchange 6"] = "the instruction that does nothing comes later",
		["Clamp: 8 br.s 12 -> br.s 10"] = "the target is a jump to 12",
		["Clamp: 10 br.s 12 -> br.s 8"] = "the target is a jump to 12",
	};

	[Test]
	public async Task OnlyHarmlessChangesAreAccepted()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		ProofSamples samples = new(game);
		SortedDictionary<string, int> rejected = new(StringComparer.Ordinal);
		List<string> accepted = [];
		foreach (ProofSample sample in samples.GetStraightLine().Concat(samples.GetBranching()).Concat(new FlowSamples(game, samples).GetAll()).ToList())
		{
			foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample))
			{
				if (FindReason(checker, mutant) is { } reason)
				{
					rejected[reason] = rejected.GetValueOrDefault(reason) + 1;
				}
				else
				{
					accepted.Add($"{sample.Method.Name}: {description}");
				}
			}
		}

		Console.WriteLine($"Rejected: {string.Join(", ", rejected.Select(r => $"{r.Key} {r.Value}"))}");
		Console.WriteLine($"Accepted: {string.Join("; ", accepted)}");
		using (Assert.Multiple())
		{
			await Assert.That(accepted.Except(Harmless.Keys)).IsEmpty();
			await Assert.That(Harmless.Keys.Except(accepted)).IsEmpty().Because("the list should not grow old");
			await Assert.That(rejected.Values.Sum()).IsGreaterThan(1000);
		}
	}

	[Test]
	public async Task SeveralThreadsGetTheSameVerdicts()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		ProofSample sample = new ProofSamples(game).Exchange();
		ProofSample[] mutants = [.. IlMutations.GetAll(game, sample).Select(m => m.Sample)];
		string[] expected = [.. mutants.Select(Describe)];
		string[] actual = new string[mutants.Length];
		rules.Questions = null;
		Parallel.For(0, mutants.Length, i => actual[i] = Describe(mutants[i]));

		await Assert.That(actual.SequenceEqual(expected)).IsTrue();

		string Describe(ProofSample mutant)
		{
			TermFactory terms = new(EngineLimits.Default);
			try
			{
				CheckResult result = checker.Check(mutant.Lift(terms), mutant.Generate(terms));
				return $"{result.Obligation}: {result.Detail}";
			}
			catch (StubException exception)
			{
				return exception.Message;
			}
		}
	}

	/// <summary>
	/// Why a body is rejected, or null if it is accepted.
	/// </summary>
	internal static string? FindReason(BodyChecker checker, ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		try
		{
			CheckResult result = checker.Check(sample.Lift(terms), sample.Generate(terms));
			return result.IsAccepted ? null : result.Obligation.ToString();
		}
		catch (StubException exception)
		{
			// Some members of the sample game are generic.
			return exception.Reason.ToString();
		}
	}
}
