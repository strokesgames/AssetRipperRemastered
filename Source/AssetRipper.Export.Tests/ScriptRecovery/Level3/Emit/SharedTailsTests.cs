using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Cases of a <c>switch</c> that end with the same call, which the machine code has only once.
/// </summary>
internal class SharedTailsTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private SampleGame Game => fixture.Game;

	private Term Self => terms.Argument(0, Game.Unit);

	/// <summary>
	/// <c>switch (x) { case 0: SetHealth(5); break; case 1: Tick(); break; case 2: Tick(); SetHealth(7); break; } SetHealth(100);</c>
	/// </summary>
	[Test]
	public async Task EveryCaseHasItsOwnLastStatement()
	{
		LiftedMethod method = CreateSwitch(false);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(method)).IsEqualTo("switch (P_0)\n{\ncase 0:\nSetHealth(5);\nbreak;\ncase 1:\nTick();\nbreak;\ncase 2:\nTick();\nSetHealth(7);\nbreak;\n}\nSetHealth(100);");
			await Assert.That(SharedTails.Apply(method)).IsNotEqualTo(method);
		}
	}

	/// <summary>
	/// If every way goes through the call, it simply comes behind the switch.
	/// </summary>
	[Test]
	public async Task StatementOfAllCasesIsNotCopied()
	{
		LiftedMethod method = CreateSwitch(true);

		await Assert.That(SharedTails.Apply(method)).IsEqualTo(method);
	}

	private LiftedMethod CreateSwitch(bool isForAll)
	{
		ManagedMethod method = fixture.AddMethod("Run", null, Game.Int32);
		Term health = terms.Symbol(4, 0, 32, Game.Int32);
		int tail = isForAll ? 4 : 5;
		ImmutableArray<Term> passed = isForAll ? [terms.Constant(6, 32)] : [];
		return new LiftedMethod(method, terms, [],
		[
			CreateBlock(0, [], r => BlockExit.Switch(terms.Argument(1, Game.Int32), [new BlockEdge(1, []), new BlockEdge(2, []), new BlockEdge(3, [])], new BlockEdge(tail, passed))),
			CreateBlock(1, [], r => BlockExit.Jump(new BlockEdge(4, [terms.Constant(5, 32)]))),
			CreateBlock(2, [], r =>
			{
				r.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [Self]);
				return BlockExit.Jump(new BlockEdge(tail, passed));
			}),
			CreateBlock(3, [], r =>
			{
				r.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [Self]);
				return BlockExit.Jump(new BlockEdge(4, [terms.Constant(7, 32)]));
			}),
			CreateBlock(4, [health], r =>
			{
				r.Call(0, Game.FindMethod("Unit", "SetHealth"), [Self, health]);
				return BlockExit.Jump(new BlockEdge(5, []));
			}),
			CreateBlock(5, [], r =>
			{
				r.Call(0, Game.FindMethod("Unit", "SetHealth"), [Self, terms.Constant(100, 32)]);
				return BlockExit.Return(null);
			}),
		]);
	}

	private LiftedBlock CreateBlock(int index, ImmutableArray<Term> parameters, Func<EffectRecorder, BlockExit> run)
	{
		EffectRecorder recorder = new(terms, index, [Self], []);
		BlockExit exit = run(recorder);
		return new LiftedBlock(index, (ulong)index, parameters, [Self], [], [.. recorder.Effects], exit);
	}
}
