using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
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
	private const MethodAttributes StaticMethod = MethodAttributes.Public | MethodAttributes.Static;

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
	/// Both states go to the same code, and a native compiler stores the state and the value in the order that it likes. Nobody can see
	/// that, because nothing happens between the two.
	/// </summary>
	[Test]
	[Arguments(false, false)]
	[Arguments(true, false)]
	[Arguments(false, true)]
	public async Task ALoopHasYieldReturn(bool isStateFirst, bool isRunningLate)
	{
		LiftedMethod moveNext = iterator.LiftLoop(isStateFirst, isRunningLate);
		CheckResult result = Fixture.Check(moveNext, Fixture.Generate(moveNext));
		iterator.Attach(moveNext);
		iterator.Attach(iterator.LiftStart());
		IteratorOutcome? outcome = IteratorFinisher.Finish(iterator.Start.Definition, m => true, out string? problem);

		using (Assert.Multiple())
		{
			await Assert.That(result.Detail).IsNull();
			await Assert.That((outcome, problem)).IsEqualTo((IteratorOutcome.Source, null));
			await Assert.That(Fixture.PrintType(Game.Unit, "Count")).IsEqualTo("while (P_0 < 5)\n{\nint num = P_0 + 1;\nP_0 = num;\nyield return num;\n}");
		}
	}

	/// <summary>
	/// The stores of an iterator only change places if they directly follow each other and go to different places.
	/// </summary>
	[Test]
	public async Task StoresOfAnIteratorHaveAnOrder()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Store(false, ('c', 2), ('l', 3), ('s', -1), ('s', 1))).IsEqualTo("s-1 l3 c2 s1");
			await Assert.That(Store(false, ('l', 1), ('s', 0), ('l', 2))).IsEqualTo("s0 l1 l2").Because("the start of an iterator stores its arguments, too");
			await Assert.That(Store(false, ('s', -1), ('l', 1), ('c', 2), ('s', 1))).IsEqualTo("s-1 l1 c2 s1").Because("that is how compilers write it");
			await Assert.That(Store(false, ('c', 1), ('c', 2), ('l', 3), ('l', 4))).IsEqualTo("l3 l4 c1 c2").Because("the last value of each place counts");
			await Assert.That(Store(false, ('c', 1), ('s', -1), ('s', 1))).IsEqualTo("s-1 c1 s1");
			await Assert.That(Store(false, ('s', 2), ('s', -1))).IsEqualTo("s2 s-1").Because("both go to the same place");
			await Assert.That(Store(true, ('s', 1), ('c', 2), ('l', 3), ('s', -1))).IsEqualTo("s1 c2 l3 s-1").Because("a call comes after each");
		}

		string Store(bool hasCalls, params (char Field, int Value)[] stores)
		{
			LiftedMethod method = EmissionFixture.Lift(iterator.MoveNext, (t, r) =>
			{
				foreach ((char name, int value) in stores)
				{
					ManagedField field = name switch { 's' => iterator.State, 'c' => iterator.Current, _ => iterator.Limit };
					r.Store(0, t.FieldAddress(t.Argument(0, iterator.States), field), Game.Int32, t.Constant(unchecked((uint)value), 32));
					if (hasCalls)
					{
						r.Call(0, Game.FindMethod("Unit", "GetCount"), []);
					}
				}
				return t.Constant(1, 8);
			});
			return string.Join(' ', method.Blocks[0].Effects.Where(e => e.Kind is EffectKind.Store).Select(e =>
				$"{(((ManagedField)e.Arguments[0].Tag!) == iterator.State ? 's' : ((ManagedField)e.Arguments[0].Tag!) == iterator.Current ? 'c' : 'l')}{unchecked((int)(uint)e.Arguments[1].Value)}"));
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

	/// <summary>
	/// An iterator that does not use its object does not keep it, so nothing says which one it was. Any object is right, but only one that
	/// the source has there for sure.
	/// </summary>
	[Test]
	public async Task AnObjectThatTheIteratorDoesNotUseIsOneThatIsThere()
	{
		ManagedMethod start = Fixture.Define(Game.Unit, "Count", MethodAttributes.Public, iterator.Enumerator, [], Create);
		iterator.Start.Definition.Name = "CountAll";
		Fixture.Meanings.Remove(iterator.Start);
		ManagedMethod take = Fixture.AddMethod("Take", null, iterator.Enumerator);
		string source = Fixture.Print(Fixture.AddMethod("Run", null), (t, r) =>
		{
			r.Call(0, take, [t.Argument(0, Game.Unit), Create(t, r)]);
			return null;
		});
		ManagedMethod elsewhere = Fixture.AddMethod(Game.Registry.Definition!, "RunFirst", StaticMethod, null, Game.Unit, Game.Unit);
		string first = Fixture.Print(elsewhere, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, Game.Unit));
			r.Call(0, take, [t.Argument(1, Game.Unit), Create(t, r)]);
			return null;
		});
		StubReason? unclear = Fixture.FindReason(Fixture.AddMethod(Game.Registry.Definition!, "RunBoth", StaticMethod, null, Game.Unit, Game.Unit), (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(0, Game.Unit));
			r.CheckNotNull(0, t.Argument(1, Game.Unit));
			r.Call(0, take, [t.Argument(1, Game.Unit), Create(t, r)]);
			return null;
		});

		using (Assert.Multiple())
		{
			await Assert.That(source).IsEqualTo("Take(Count());");
			await Assert.That(first).IsEqualTo("P_1.Take(P_1.Count());");
			await Assert.That(unclear).IsNotNull();
			await Assert.That(start.Definition.Name!.Value).IsEqualTo("Count");
		}

		Term Create(TermFactory terms, EffectRecorder recorder)
		{
			Term created = recorder.Allocate(0, iterator.States);
			recorder.Call(0, Game.ObjectConstructor, [created]);
			recorder.Store(0, terms.FieldAddress(created, iterator.State), Game.Int32, terms.Constant(0, 32));
			return created;
		}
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
