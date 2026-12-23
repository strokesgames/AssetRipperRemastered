using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Changes the bodies that the generator writes for methods with branches and loops. The checker has to notice every change that
/// matters.
/// </summary>
internal class GeneratedBranchMutationTests
{
	/// <summary>
	/// The changes that make no difference, each with its reason.
	/// </summary>
	private static readonly Dictionary<string, string> Harmless = new(StringComparer.Ordinal)
	{
		["Strike: exchange 0"] = "the order of the two sides of an equality does not matter",
		["Strike: 3 brtrue.s 11 -> brtrue.s 10"] = "both targets are ret",
		["Strike: 6 brfalse.s 11 -> brfalse.s 10"] = "both targets are ret",
		["Strike: 9 callvirt Unit.SetHealth -> call Unit.SetHealth"] = "the object was compared with null before",
		["Strike: exchange 10"] = "both instructions are ret",
		["Score: exchange 10"] = "the order of the operands of an addition does not matter",
		["Score: exchange 14"] = "the order of the operands of a product does not matter",
		["Sum: exchange 8"] = "both locals start with 0",
		["Sum: exchange 11"] = "the order of the operands of an addition does not matter",
		["Sum: exchange 15"] = "the order of the operands of an addition does not matter",
		["TotalHealth: exchange 4"] = "the order of the two sides of an equality does not matter",
		["TotalHealth: exchange 16"] = "the order of the two sides of an equality does not matter",
		["TotalHealth: 7 brtrue.s 20 -> brtrue.s 16"] = "null is compared with null again",
		["TotalHealth: 19 brfalse.s 8 -> brfalse.s 4"] = "the object is compared with null again",
	};

	[Test]
	public async Task OnlyHarmlessChangesOfGeneratedBodiesAreAccepted()
	{
		SampleGame game = new();
		AccessRules access = new(game.Model);
		FixedSummaries summaries = new();
		BodyGenerator generator = new(new BodyPlanner(game.Model, access, summaries), new IlWriter(game.Model, access));
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), access, summaries);
		SortedDictionary<string, int> rejected = new(StringComparer.Ordinal);
		List<string> accepted = [];
		foreach (BranchingMethod branching in BranchingMethods.GetAll(game))
		{
			ProofSample sample = CreateSample(game, generator, branching.Sample);
			string name = sample.Method.Name;
			await Assert.That(BodyMutationTests.FindReason(checker, sample)).IsNull().Because(name);
			rejected[name] = 0;
			foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample))
			{
				if (BodyMutationTests.FindReason(checker, mutant) is null)
				{
					accepted.Add($"{name}: {description}");
				}
				else
				{
					rejected[name]++;
				}
			}
		}

		TestContext.Current?.Output.WriteLine(string.Join('\n', accepted));
		using (Assert.Multiple())
		{
			await Assert.That(accepted.Except(Harmless.Keys)).IsEmpty();
			await Assert.That(Harmless.Keys.Except(accepted)).IsEmpty().Because("the list should not grow old");
			await Assert.That(rejected.Values.Min()).IsGreaterThanOrEqualTo(5);
		}
	}

	/// <summary>
	/// Generates a body and writes its branches in the short form with indices, which the changes need.
	/// </summary>
	private static ProofSample CreateSample(SampleGame game, BodyGenerator generator, ProofSample sample)
	{
		GeneratedBody body = Generate(new TermFactory(EngineLimits.Default));
		List<CilInstruction> code = [.. body.Body.Instructions];
		return new ProofSample(sample.Method, sample.Lift, [.. code.Select(Convert)], [.. body.Body.LocalVariables.Select(l => game.Model.GetManagedType(l.VariableType))], t => Generate(t).Witness.CutPoints, body.Witness.EmptyCalls);

		GeneratedBody Generate(TermFactory terms)
		{
			return generator.Generate(sample.Lift(terms));
		}

		CilInstruction Convert(CilInstruction instruction)
		{
			if (instruction.Operand is not CilInstructionLabel label)
			{
				return new CilInstruction(instruction.OpCode, instruction.Operand);
			}
			CilOpCode opCode = instruction.OpCode.Code switch
			{
				CilCode.Br => CilOpCodes.Br_S,
				CilCode.Brtrue => CilOpCodes.Brtrue_S,
				CilCode.Brfalse => CilOpCodes.Brfalse_S,
				_ => throw new NotSupportedException(instruction.OpCode.ToString()),
			};
			return new CilInstruction(opCode, code.FindIndex(i => ReferenceEquals(i, label.Instruction)));
		}
	}
}
