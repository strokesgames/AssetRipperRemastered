using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Paths that end with the check of a reference that is null on them. What comes behind it does not count, and everything else does.
/// </summary>
internal class EndedPathTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamples samples;
	private readonly SampleRules rules;
	private readonly BodyChecker checker;
	private readonly ManagedMethod method;

	/// <summary>
	/// The method in all tests is <c>static int Run(Unit unit, Unit other, bool flag) { unit.Tick(); return 0; }</c>.
	/// </summary>
	public EndedPathTests()
	{
		samples = new ProofSamples(game);
		rules = new SampleRules(game);
		checker = new BodyChecker(game.Model, new SampleTypeLayout(game.Model), rules, rules);
		method = samples.AddMethod("Run", game.Int32, game.Unit, game.Unit, game.Boolean);
	}

	private CilInstruction Tick => new(CilOpCodes.Callvirt, game.FindMethod("Unit", "Tick").Definition);

	/// <summary>
	/// <c>if (unit == null) { ((Unit)null).Tick(); return 7; } unit.Tick(); return 0;</c> is strange but right: nobody ever gets the 7.
	/// </summary>
	[Test]
	public async Task WhatComesBehindTheCheckDoesNotCount()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Check([new(CilOpCodes.Ldnull), Tick, new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Ret)])).IsEqualTo("None");
			await Assert.That(Check([new(CilOpCodes.Ldarg_0), Tick, .. SetCount(5), new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Ret)])).IsEqualTo("None");
		}
	}

	/// <summary>
	/// Everything in front of the check happens before the exception.
	/// </summary>
	[Test]
	public async Task WhatComesBeforeTheCheckCounts()
	{
		CilInstruction[] end = [new(CilOpCodes.Ldnull), Tick, new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)];
		using (Assert.Multiple())
		{
			await Refuse("a store", [.. SetCount(5), .. end]);
			await Refuse("a call", [new(CilOpCodes.Ldarg_1), Tick, .. end]);
			await Refuse("a static constructor", [new(CilOpCodes.Ldsfld, game.FindField("Registry", "size").Definition), new(CilOpCodes.Pop), .. end]);
			await Refuse("a new object", [new(CilOpCodes.Newobj, game.Unit.Definition!.Methods.Single(m => m.IsConstructor && !m.IsStatic)), new(CilOpCodes.Pop), .. end]);
			await Refuse("another exception", [new(CilOpCodes.Ldc_I4_M1), new(CilOpCodes.Newarr, game.Int32.Definition), new(CilOpCodes.Pop), .. end]);
			await Refuse("no check at all", [new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)]);
			await Refuse("an end that throws something else", [new(CilOpCodes.Ldarg_1), new(CilOpCodes.Throw)]);
		}

		async Task Refuse(string name, CilInstruction[] whenNull)
		{
			await Assert.That(Check(whenNull)).IsNotEqualTo("None").Because(name);
		}
	}

	/// <summary>
	/// A check that fails on this path of the IL has to fail in the machine code, too.
	/// </summary>
	[Test]
	public async Task TheCheckHasToFailOnBothSides()
	{
		CilInstruction[] end = [new(CilOpCodes.Ldnull), Tick, new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)];
		using (Assert.Multiple())
		{
			await Assert.That(Check(end, new(CilOpCodes.Ldarg_1))).IsNotEqualTo("None").Because("the other object is null, and not this one");
			await Assert.That(Check(end, new(CilOpCodes.Ldarg_2))).IsNotEqualTo("None").Because("the flag says nothing about the object");
			await Assert.That(Check([new(CilOpCodes.Ldarg_1), Tick, new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)])).IsNotEqualTo("None").Because("the other object can exist");
		}
	}

	/// <summary>
	/// <c>try { unit.Tick(); } catch { return 7; } return 0;</c>: only the IL has a handler, so the exception does not end the method there.
	/// </summary>
	[Test]
	public async Task AHandlerInTheIlCounts()
	{
		TermFactory terms = new(EngineLimits.Default);
		ProofSample sample = new(method, Lift,
			[
				new(CilOpCodes.Ldarg_0), Tick, new(CilOpCodes.Leave_S, 7),
				new(CilOpCodes.Pop), new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Stloc_0), new(CilOpCodes.Leave_S, 7),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32], t => [new CutPoint(0, 0, [])], [])
		{
			Handlers = [new ProofSampleHandler(CilExceptionHandlerType.Exception, game.Model.ObjectType, 0, 3, 3, 7)],
		};

		await Assert.That(checker.Check(sample.Lift(terms), sample.Generate(terms)).IsAccepted).IsFalse();
	}

	/// <summary>
	/// <c>static void Guard(Unit unit) { try { unit.Tick(); } catch { } }</c> in place of <c>unit.Tick()</c>. Nobody makes a meaning of a
	/// method with a handler, but if somebody did, the replay would lose the handler.
	/// </summary>
	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task ACalleeWithAHandlerIsNotReplayed(bool hasHandler)
	{
		ManagedMethod guard = samples.AddMethod("Guard", samples.VoidType, game.Unit);
		TermFactory own = new(EngineLimits.Default);
		Term caught = CaughtException.Create(own, game.Model, 1);
		LiftedBlock call = FlowSamples.Block(own, 0, [], [], r => Call(own, r, null));
		rules.Meanings[guard] = new CalleeMeaning(new LiftedMethod(guard, own, [], hasHandler
			? [call.Change(new BlockEdge(1, [])), ProofSamplesWithHandlers.Handler(FlowSamples.Block(own, 1, [], [caught], r => BlockExit.Return(null)), caught)]
			: [call]));
		TermFactory terms = new(EngineLimits.Default);
		ProofSample sample = new(method, Lift, [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, guard.Definition), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)], [], t => [new CutPoint(0, 0, [])], []);
		LiftedMethod lifted = sample.Lift(terms);
		GeneratedBody body = new(sample.Generate(terms).Body, new Witness([new CutPoint(0, 0, [])], [], [], [1]));

		await Assert.That(checker.Check(lifted, body).IsAccepted).IsEqualTo(!hasHandler);
	}

	private CilInstruction[] SetCount(int value)
	{
		return [CilInstruction.CreateLdcI4(value), new(CilOpCodes.Stsfld, game.FindField("Unit", "count").Definition)];
	}

	/// <summary>
	/// Checks <c>if (tested is null) { .. } unit.Tick(); return 0;</c>.
	/// </summary>
	private string Check(CilInstruction[] whenNull, CilInstruction? tested = null)
	{
		TermFactory terms = new(EngineLimits.Default);
		ProofSample sample = new(method, Lift,
			[tested ?? new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brtrue, 2 + whenNull.Length), .. whenNull, new(CilOpCodes.Ldarg_0), Tick, new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ret)],
			[], t => [new CutPoint(0, 0, [])], []);
		return checker.Check(sample.Lift(terms), sample.Generate(terms)).Obligation.ToString();
	}

	private LiftedMethod Lift(TermFactory terms)
	{
		return ProofSamples.Method(method, terms, FlowSamples.Block(terms, 0, [], [], r => Call(terms, r, terms.Constant(0, 32))));
	}

	private BlockExit Call(TermFactory terms, EffectRecorder recorder, Term? result)
	{
		Term unit = terms.Argument(0, game.Unit);
		recorder.CheckNotNull(0, unit);
		recorder.VirtualCall(0, game.FindMethod("Unit", "Tick"), [unit]);
		return BlockExit.Return(result);
	}
}
