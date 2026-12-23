using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Methods that only call another method, whose code is in the place of that call.
/// </summary>
internal class InlinedMethodTests
{
	/// <summary>
	/// The samples with loops. A call has no place for the cut points that a loop needs.
	/// </summary>
	private static readonly string[] Loops = ["Sum", "Fibonacci", "Digits", "Drain", "Follow", "Serve", "Pairs"];

	[Test]
	public async Task ACallIsTheCodeOfItsMethod()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		int accepted = 0;

		using (Assert.Multiple())
		{
			foreach (ProofSample sample in GetSamples())
			{
				string result = Check(game, checker, sample, sample.Method, true);
				if (Loops.Contains(sample.Method.Name))
				{
					await Assert.That(result).IsNotEqualTo("None").Because($"{sample.Method} has a loop");
				}
				else
				{
					await Assert.That(result).IsEqualTo("None").Because(sample.Method.ToString());
					accepted++;
				}
				await Assert.That(Check(game, checker, sample, sample.Method, false)).IsNotEqualTo("None").Because($"nothing says that the call of {sample.Method} is its code");
				rules.Meanings.Remove(sample.Method);
				await Assert.That(Check(game, checker, sample, sample.Method, true)).IsNotEqualTo("None").Because($"nobody knows what {sample.Method} does");
			}
			await Assert.That(accepted).IsGreaterThan(25);
		}

		IEnumerable<ProofSample> GetSamples()
		{
			foreach (ProofSample sample in GetAll(game))
			{
				rules.Meanings[sample.Method] = new CalleeMeaning(sample.Lift(new TermFactory(EngineLimits.Default)));
				yield return sample;
			}
		}
	}

	/// <summary>
	/// Calls every method in place of every other one with the same parameters.
	/// </summary>
	[Test]
	public async Task ACallOfAnotherMethodIsRefused()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		ImmutableArray<ProofSample> samples = [.. GetAll(game)];
		foreach (ProofSample sample in samples)
		{
			rules.Meanings[sample.Method] = new CalleeMeaning(sample.Lift(new TermFactory(EngineLimits.Default)));
		}
		List<string> accepted = [];
		int refused = 0;
		foreach (ProofSample sample in samples)
		{
			foreach (ProofSample other in samples.Where(s => s != sample && HaveSameParameters(s.Method, sample.Method)))
			{
				if (Check(game, checker, sample, other.Method, true) == "None")
				{
					accepted.Add($"{sample.Method.Name}: {other.Method.Name}");
				}
				else
				{
					refused++;
				}
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(accepted).IsEquivalentTo(["Greater: GreaterWithoutBranch", "GreaterWithoutBranch: Greater"]).Because("these two do the same");
			await Assert.That(refused).IsGreaterThan(20);
		}
	}

	private static IEnumerable<ProofSample> GetAll(SampleGame game)
	{
		ProofSamples samples = new(game);
		// A constructor cannot be called like this, and a virtual method can be another one.
		return samples.GetStraightLine().Concat(samples.GetBranching()).Concat(new FlowSamples(game, samples).GetAll())
			.Where(s => !s.Method.Definition.IsConstructor && !s.Method.Definition.IsVirtual && !s.Method.Definition.IsAbstract)
			.ToList();
	}

	private static bool HaveSameParameters(ManagedMethod a, ManagedMethod b)
	{
		return a.IsStatic == b.IsStatic && a.ReturnType == b.ReturnType && a.ArgumentTypes.SequenceEqual(b.ArgumentTypes);
	}

	/// <summary>
	/// Checks a method that has the machine code of a sample and calls a method in its IL.
	/// </summary>
	private static string Check(SampleGame game, BodyChecker checker, ProofSample sample, ManagedMethod callee, bool isInlined)
	{
		TermFactory terms = new(EngineLimits.Default);
		LiftedMethod lifted = sample.Lift(terms);
		ManagedMethod caller = AddCaller(game, sample.Method);
		List<CilInstruction> code = [];
		for (int i = 0; i < caller.ArgumentTypes.Length; i++)
		{
			code.Add(new CilInstruction(CilOpCodes.Ldarg, i));
		}
		code.Add(new CilInstruction(CilOpCodes.Call, callee.Definition));
		code.Add(new CilInstruction(CilOpCodes.Ret));
		GeneratedBody body = new(ProofSample.CreateBody(code, []), new Witness([new CutPoint(0, 0, [])], [], [], isInlined ? [caller.ArgumentTypes.Length] : []));
		try
		{
			return checker.Check(new LiftedMethod(caller, terms, lifted.Variables, lifted.Blocks, lifted.Types), body).Obligation.ToString();
		}
		catch (StubException exception)
		{
			return exception.Reason.ToString();
		}
	}

	private static ManagedMethod AddCaller(SampleGame game, ManagedMethod method)
	{
		MethodDefinition original = method.Definition;
		TypeDefinition type = original.DeclaringType!;
		MethodDefinition caller = new($"Call{original.Name}{type.Methods.Count}", original.Attributes, (MethodSignature)original.Signature!);
		type.Methods.Add(caller);
		return game.Model.GetManagedMethod(method.Owner, caller, []);
	}
}
