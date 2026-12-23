using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// Iterators from machine code to C#.
/// </summary>
internal class IteratorTests
{
	private readonly SampleIterator iterator = new();

	private EmissionFixture Fixture => iterator.Fixture;

	private SampleGame Game => iterator.Game;

	/// <summary>
	/// The machine code has no switch and still has the state in a register, but the source is the iterator.
	/// </summary>
	[Test]
	public async Task AnIteratorHasYieldReturn()
	{
		LiftedMethod moveNext = iterator.LiftMoveNext();
		LiftedMethod start = iterator.LiftStart();
		CheckResult result = Fixture.Check(moveNext, Fixture.Generate(moveNext));
		CheckResult startResult = Fixture.Check(start, Fixture.Generate(start));
		iterator.Attach(moveNext);
		iterator.Attach(start);
		IteratorOutcome? outcome = IteratorFinisher.Finish(iterator.Start.Definition, m => true, out string? problem);

		using (Assert.Multiple())
		{
			await Assert.That(result.Detail).IsNull();
			await Assert.That(result.IsAccepted).IsTrue();
			await Assert.That(startResult.Detail).IsNull();
			await Assert.That(startResult.IsAccepted).IsTrue();
			await Assert.That((outcome, problem)).IsEqualTo((IteratorOutcome.Source, null));
			await Assert.That(Fixture.PrintType(Game.Unit, "Count")).IsEqualTo("yield return 0;\nif (P_0 < 5)\n{\nyield return 2;\n}");
		}
	}

	/// <summary>
	/// The new switch is only a plan. The checker compares it with what the machine code does in each state.
	/// </summary>
	[Test]
	public async Task AWrongCaseIsNotProven()
	{
		LiftedMethod original = iterator.LiftMoveNext();
		GeneratedBody body = Fixture.Generate(original);
		using (Assert.Multiple())
		{
			await Assert.That(Fixture.Check(iterator.LiftMoveNext(), body).IsAccepted).IsTrue();
			await Assert.That(Fixture.Check(iterator.LiftMoveNext(second: 3), body).IsAccepted).IsFalse().Because("the second value is another one");
			await Assert.That(Fixture.Check(iterator.LiftMoveNext(lastCase: 3), body).IsAccepted).IsFalse().Because("the machine code ends in another state");
			CilInstruction dispatch = body.Body.Instructions.Single(i => i.OpCode.Code is CilCode.Switch);
			dispatch.Operand = ((IList<ICilLabel>)dispatch.Operand!).Reverse().ToList();
			await Assert.That(Fixture.Check(original, body).IsAccepted).IsFalse().Because("the cases are in the wrong order");
		}
	}

	/// <summary>
	/// As long as its code is a stub, an iterator is one without values.
	/// </summary>
	[Test]
	public async Task AnIteratorWithoutCodeIsEmpty()
	{
		iterator.Attach(iterator.LiftStart());

		await Assert.That(Fixture.PrintType(Game.Unit, "Count")).IsEqualTo("yield break;");
	}

	/// <summary>
	/// <c>StartCoroutine(Count(3))</c>, where the native compiler has put the start of the iterator into its caller.
	/// </summary>
	[Test]
	public async Task TheCallerOfAnIteratorCallsIt()
	{
		iterator.Attach(iterator.LiftStart());
		ManagedMethod take = Fixture.AddMethod("Take", null, iterator.Enumerator);
		string source = Fixture.Print(Fixture.AddMethod("Run", null), (t, r) =>
		{
			Term unit = t.Argument(0, Game.Unit);
			r.Call(0, take, [unit, iterator.Create(t, r, unit, t.Constant(3, 32))]);
			return null;
		});

		await Assert.That(source).IsEqualTo("Take(Count(3));");
	}

	[Test]
	public async Task AnotherCallIsNotProven()
	{
		ManagedMethod take = Fixture.AddMethod("Take", null, iterator.Enumerator);
		ManagedMethod run = Fixture.AddMethod("Run", null, Game.Unit);
		GeneratedBody body = Fixture.Generate(Lift(0, 3, 0));
		using (Assert.Multiple())
		{
			await Assert.That(Fixture.Check(Lift(0, 3, 0), body).IsAccepted).IsTrue();
			await Assert.That(Fixture.Check(Lift(0, 4, 0), body).IsAccepted).IsFalse().Because("the argument is another one");
			await Assert.That(Fixture.Check(Lift(1, 3, 0), body).IsAccepted).IsFalse().Because("the object is another one");
			await Assert.That(Fixture.Check(Lift(0, 3, 1), body).IsAccepted).IsFalse().Because("the iterator does not start at its beginning");
			await Assert.That(Fixture.FindReason(Lift(0, 3, 1))).IsNotNull().Because("no call of the iterator does that");
		}

		LiftedMethod Lift(int unit, uint limit, int state)
		{
			return EmissionFixture.Lift(run, (t, r) =>
			{
				Term argument = t.Argument(unit, Game.Unit);
				r.CheckNotNull(0, argument);
				r.Call(0, take, [t.Argument(0, Game.Unit), iterator.Create(t, r, argument, t.Constant(limit, 32), state)]);
				return null;
			});
		}
	}

	/// <summary>
	/// Only the iterator itself can use its class, and only in the way that the decompiler knows.
	/// </summary>
	[Test]
	public async Task OtherUsesOfTheClassAreRefused()
	{
		CilInstruction[] create = [new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Newobj, iterator.Constructor.Definition), new(CilOpCodes.Stloc_0)];
		CilInstruction[] unit = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Stfld, iterator.Unit.Definition)];
		CilInstruction[] limit = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, iterator.Limit.Definition)];
		CilInstruction[] end = [new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret)];
		CilInstruction duplicate = new(CilOpCodes.Dup);

		using (Assert.Multiple())
		{
			await Assert.That(FindProblem([.. create, .. unit, .. limit, .. end])).IsNull();
			await Assert.That(FindProblem([.. create, .. end])).IsNull();
			await Assert.That(FindProblem([.. create[..2], duplicate, .. unit[1..], duplicate, .. limit[1..], end[1]])).IsNull().Because("compilers use no local");
			await Assert.That(FindProblem([new(CilOpCodes.Ldarg_0), .. end[1..]])).IsNull().Because("there is no iterator");
			await Assert.That(FindProblem([new(CilOpCodes.Ldc_I4_1), .. create[1..], .. end])).IsNotNull().Because("no iterator starts in its second state");
			await Assert.That(FindProblem([new(CilOpCodes.Ldarg_1), .. create[1..], .. end])).IsNotNull().Because("the state is an argument");
			await Assert.That(FindProblem([.. create, .. unit, .. unit, .. end])).IsNotNull().Because("a field gets two values");
			await Assert.That(FindProblem([.. create, .. limit, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, iterator.Current.Definition), .. end])).IsNotNull().Because("an argument is in two fields");
			await Assert.That(FindProblem([.. create, new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_3), limit[2], .. end])).IsNotNull().Because("a field gets a number");
			await Assert.That(FindProblem([.. create, .. unit, new(CilOpCodes.Ldnull), end[1]])).IsNotNull().Because("something else is returned");
			await Assert.That(FindProblem([.. create, new(CilOpCodes.Nop), .. end])).IsNotNull().Because("something else happens");
			await Assert.That(FindProblem([.. create, .. create, .. end])).IsNotNull().Because("there are two objects");
			await Assert.That(Fixture.FindReason(Fixture.AddMethod("Other", iterator.Enumerator, Game.Int32), (t, r) =>
			{
				Term created = iterator.Create(t, r, t.Argument(0, Game.Unit), t.Argument(1, Game.Int32));
				r.Store(0, t.FieldAddress(created, iterator.Limit), Game.Int32, t.Constant(1, 32));
				return created;
			})).IsNotNull().Because("the source cannot name the field");
		}

		string? FindProblem(CilInstruction[] code)
		{
			CilMethodBody body = new();
			body.LocalVariables.Add(new CilLocalVariable(iterator.States.Signature));
			body.Instructions.AddRange(code.Select(i => new CilInstruction(i.OpCode, i.Operand)));
			return IteratorStartRules.FindProblem(iterator.Start.Definition, body);
		}
	}

	[Test]
	[Arguments("Count", "<Count>d__5", true)]
	[Arguments("Count", "<Count>d__5`1", true)]
	[Arguments("Count", "<CountAll>d__5", false)]
	[Arguments("Count", "<Count>c__Iterator0", false)]
	[Arguments("Count", "<>c__DisplayClass5_0", false)]
	[Arguments("System.Collections.IEnumerable.GetEnumerator", "<System-Collections-IEnumerable-GetEnumerator>d__7", true)]
	[Arguments("<Run>g__Count|3_0", "<<Run>g__Count|3_0>d", true)]
	[Arguments("<Run>b__3_0", "<<Run>b__3_0>d", true)]
	public async Task TheClassHasTheNameOfItsMethod(string method, string type, bool isIterator)
	{
		iterator.Start.Definition.Name = method;
		iterator.States.Definition!.Name = type;
		using (Assert.Multiple())
		{
			await Assert.That(SourceNames.IsIteratorOf(iterator.Start.Definition, iterator.States.Definition)).IsEqualTo(isIterator);
			await Assert.That(SourceNames.FindIterators(iterator.States.Definition).Contains(iterator.Start.Definition)).IsEqualTo(isIterator);
		}
	}

	[Test]
	public async Task AClassWithoutTheMarkOfTheCompilerIsNoIterator()
	{
		bool isIterator = SourceNames.IsIteratorOf(iterator.Start.Definition, iterator.States.Definition);
		iterator.States.Definition!.CustomAttributes.Clear();
		bool isStillOne = SourceNames.IsIteratorOf(iterator.Start.Definition, iterator.States.Definition);

		await Assert.That((isIterator, isStillOne)).IsEqualTo((true, false));
	}
}
