using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// The mistakes for <see cref="MutationValidation"/>.
/// </summary>
internal class BodyMutatorTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamples samples;
	private readonly BodyChecker checker;

	public BodyMutatorTests()
	{
		samples = new ProofSamples(game);
		SampleRules rules = new(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
	}

	/// <summary>
	/// Reading and writing alone changes nothing, and neither does moving instructions if everything that names them moves, too.
	/// </summary>
	[Test]
	public async Task ABodyStaysTheSameWithoutAMistake()
	{
		int count = 0;
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in GetSamples())
			{
				TermFactory terms = new(EngineLimits.Default);
				LiftedMethod method = sample.Lift(terms);
				GeneratedBody original = sample.Generate(terms);
				MutableBody body = MutableBody.Read(sample.Method, original.Body);
				Mutant same = new("nothing", body, i => i);
				await Assert.That(checker.Check(method, same.Create(original.Witness, body.Steps.Length)!).Detail).IsNull().Because(sample.Method.ToString());
				await Assert.That(MutableBody.Read(sample.Method, body.Write()!).IsSameAs(body)).IsTrue();

				// An instruction that does nothing makes room in front of the first one of the method.
				MutableStep nothing = new(AsmResolver.PE.DotNet.Cil.CilOpCodes.Nop, null);
				Mutant moved = body.Replace("room", 1, 0, nothing);
				await Assert.That(moved.Body.Steps.Length).IsEqualTo(body.Steps.Length + 1);
				count++;
			}
		}
		await Assert.That(count).IsGreaterThan(20);
	}

	[Test]
	public async Task EveryKindOfMistakeIsMade()
	{
		BodyMutator mutator = new(game.Model);
		List<string> descriptions = [];
		int refused = 0;
		foreach (ProofSample sample in GetSamples())
		{
			TermFactory terms = new(EngineLimits.Default);
			LiftedMethod method = sample.Lift(terms);
			GeneratedBody original = sample.Generate(terms);
			MutableBody body = MutableBody.Read(sample.Method, original.Body);
			foreach (Mutant mutant in mutator.GetAll(body))
			{
				descriptions.Add(mutant.Description);
				if (mutant.Create(original.Witness, body.Steps.Length) is not { } changed || !IsAccepted(method, changed))
				{
					refused++;
				}
			}
		}

		using (Assert.Multiple())
		{
			foreach (string kind in new[] { "exchange operands", "remove statement", "repeat statement", "move statement", "handler 0: start", "handler 0: end of handler", "handler 0: type", "handler 0: removed", "handler 0: after 1", "add -> sub", "stfld", "ldarg.s 0 -> ldarg.s 1", "brfalse" })
			{
				await Assert.That(descriptions.Any(d => d.Contains(kind, StringComparison.Ordinal))).IsTrue().Because(kind);
			}
			await Assert.That(refused).IsGreaterThan(descriptions.Count * 8 / 10);
		}
	}

	private bool IsAccepted(LiftedMethod method, GeneratedBody body)
	{
		try
		{
			return checker.Check(method, body).IsAccepted;
		}
		catch (StubException)
		{
			return false;
		}
	}

	private IEnumerable<ProofSample> GetSamples()
	{
		return samples.GetStraightLine().Concat(samples.GetBranching()).Concat(new FlowSamples(game, samples).GetAll()).Concat(new ProofSamplesWithHandlers(game, samples).GetAll()).ToList();
	}
}
