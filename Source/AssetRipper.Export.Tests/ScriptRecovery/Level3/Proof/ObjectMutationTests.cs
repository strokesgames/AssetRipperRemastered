using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that IL for arrays, casts, boxes and exceptions is only accepted without mistakes.
/// </summary>
internal class ObjectMutationTests
{
	private static readonly ImmutableArray<ImmutableArray<CilOpCode>> SimilarOperations =
	[
		[CilOpCodes.Ldelem_I4, CilOpCodes.Ldelem_U4, CilOpCodes.Ldelem_I2, CilOpCodes.Ldelem_I8, CilOpCodes.Ldelem_R4, CilOpCodes.Ldelem_Ref],
		[CilOpCodes.Stelem_I4, CilOpCodes.Stelem_I2, CilOpCodes.Stelem_I8, CilOpCodes.Stelem_R4, CilOpCodes.Stelem_Ref],
		[CilOpCodes.Castclass, CilOpCodes.Isinst, CilOpCodes.Unbox_Any, CilOpCodes.Unbox, CilOpCodes.Box, CilOpCodes.Newarr],
		[CilOpCodes.Throw, CilOpCodes.Ret, CilOpCodes.Pop],
		[CilOpCodes.Ldlen, CilOpCodes.Nop],
	];

	/// <summary>
	/// The changes that make no difference, each with its reason.
	/// </summary>
	private static readonly Dictionary<string, string> Harmless = new(StringComparer.Ordinal)
	{
		["Convert: repeat 1"] = "the second cast does nothing",
		["Convert: 1 castclass Unit -> unbox.any Unit"] = "for a class it is the same instruction",
		["Test: repeat 1"] = "the second test has the same answer",
		["Promote: repeat 1"] = "the second test has the same answer",
		["Count: 2 conv.i4 -> conv.u4"] = "a length is never negative",
		["Count: repeat 2"] = "the second conversion changes nothing",
		["Pick: 2 ldelem.i4 -> ldelem.u4"] = "the sign of a number with 32 bits is not in the instruction",
		["Look: repeat 4"] = "the second cast does nothing",
		["Look: 4 castclass Unit -> isinst Unit"] = "the object is known to be a unit there",
		["Look: 4 castclass Unit -> unbox.any Unit"] = "for a class it is the same instruction",
		["Fail: repeat 0"] = "an exception clears the stack",
	};

	[Test]
	public async Task TheSamplesAreAccepted()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		using (Assert.Multiple())
		{
			foreach (ProofSample sample in new ProofSamplesWithObjects(game).GetAll())
			{
				await Assert.That(FindReason(checker, sample)).IsNull().Because(sample.Method.Name);
			}
		}
	}

	[Test]
	public async Task OnlyHarmlessChangesAreAccepted()
	{
		SampleGame game = new();
		SampleRules rules = new(game);
		BodyChecker checker = new(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		int rejected = 0;
		List<string> accepted = [];
		foreach (ProofSample sample in new ProofSamplesWithObjects(game).GetAll())
		{
			int count = 0;
			foreach ((string description, ProofSample mutant) in IlMutations.GetAll(game, sample).Concat(GetMore(game, sample)))
			{
				if (FindReason(checker, mutant) is null)
				{
					accepted.Add($"{sample.Method.Name}: {description}");
				}
				else
				{
					count++;
				}
			}
			rejected += count;
			await Assert.That(count).IsGreaterThanOrEqualTo(5).Because(sample.Method.Name);
		}

		Console.WriteLine($"Rejected {rejected}, accepted: {string.Join("; ", accepted)}");
		using (Assert.Multiple())
		{
			await Assert.That(accepted.Except(Harmless.Keys)).IsEmpty();
			await Assert.That(rejected).IsGreaterThan(150);
		}
	}

	/// <summary>
	/// The mistakes that only concern the instructions of these samples.
	/// </summary>
	private static IEnumerable<(string, ProofSample)> GetMore(SampleGame game, ProofSample sample)
	{
		for (int i = 0; i < sample.Code.Length; i++)
		{
			CilInstruction instruction = sample.Code[i];
			foreach (CilOpCode other in SimilarOperations.Where(g => g.Contains(instruction.OpCode)).SelectMany(g => g).Where(o => o != instruction.OpCode))
			{
				string operand = instruction.Operand is TypeDefinition type ? $" {type.Name}" : "";
				yield return ($"{i} {instruction.OpCode.Mnemonic}{operand} -> {other.Mnemonic}{operand}", sample with { Code = sample.Code.SetItem(i, new CilInstruction(other, instruction.Operand)) });
			}
			if (instruction.Operand is TypeDefinition named)
			{
				foreach (ManagedType other in new[] { game.Unit, game.FindType("Entity"), game.Point, game.Byte, game.Boolean, game.Single, game.Int32, game.FindType("Mode"), game.Model.ObjectType }.Where(t => t.Definition != named))
				{
					yield return ($"{i} {named.Name} -> {other}", sample with { Code = sample.Code.SetItem(i, new CilInstruction(instruction.OpCode, other.Definition)) });
				}
			}
			if (instruction.OpCode == CilOpCodes.Conv_I4)
			{
				yield return ($"{i} conv.i4 -> conv.u4", sample with { Code = sample.Code.SetItem(i, new CilInstruction(CilOpCodes.Conv_U4)) });
			}
		}
	}

	private static string? FindReason(BodyChecker checker, ProofSample sample)
	{
		TermFactory terms = new(EngineLimits.Default);
		try
		{
			CheckResult result = checker.Check(sample.Lift(terms), sample.Generate(terms));
			return result.IsAccepted ? null : $"{result.Obligation}: {result.Detail}";
		}
		catch (StubException exception)
		{
			return exception.Reason.ToString();
		}
	}
}
