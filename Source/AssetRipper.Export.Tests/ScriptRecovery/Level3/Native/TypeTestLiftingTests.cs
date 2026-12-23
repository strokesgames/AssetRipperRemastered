using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// How comparisons of classes become casts and type tests, and how values get into boxes and out of them.
/// </summary>
internal class TypeTestLiftingTests
{
	private const int Hierarchy = 200;
	private const int Depth = 304;
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private ManagedType ObjectType => Game.Model.ObjectType;

	private Term Self => Terms.Argument(0, ObjectType);

	/// <summary>
	/// <c>return ((Unit)x).health;</c>
	/// </summary>
	[Test]
	public async Task ACastLooksAtTheAncestors()
	{
		LiftedMethod lifted = Lift(Game.Int32, c => Cast(c, HelperRole.ThrowInvalidCast, Hierarchy));
		EffectRecorder expected = new(Terms, 0, [], []);
		expected.CheckCast(0, Self, Game.Unit);
		expected.CheckNotNull(0, Self);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(2);
			await Assert.That(lifted.Blocks[0].Effects.Zip(expected.Effects, (a, b) => a.IsSameAs(b)).All(s => s)).IsTrue();
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, 0, [], []).Load(Terms.FieldAddress(Self, Game.FindField("Unit", "health")), Game.Int32));
			await Assert.That(FindReason(Game.Int32, c => Cast(c, HelperRole.ThrowArrayTypeMismatch, Hierarchy))).IsNotNull().Because("it throws something else");
			await Assert.That(FindReason(Game.Int32, c => Cast(c, HelperRole.ThrowInvalidCast, Hierarchy + 8))).IsNotNull().Because("that is not the table");
		}
	}

	/// <summary>
	/// <c>return (x as Unit).health;</c> throws the same exception for null and for an object of another type.
	/// </summary>
	[Test]
	public async Task ATestWhoseResultIsUsedIsACheckOfTheResult()
	{
		LiftedMethod lifted = Lift(Game.Int32, c => Test(c, HelperRole.ThrowNullReference));
		Term tested = Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[0]).IsSameReferenceAs(tested);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, 0, [], []).Load(Terms.FieldAddress(Self, Game.FindField("Unit", "health")), Game.Int32));
		}
	}

	/// <summary>
	/// <c>if (x is Unit) { return ((Unit)x).health; } return 7;</c>
	/// </summary>
	[Test]
	public async Task ATestWithTwoWaysIsABranch()
	{
		LiftedMethod lifted = Lift(Game.Int32, c => Test(c, null));
		Term isUnit = Terms.IsInstance(Self, Game.Unit);
		LiftedBlock whenRight = lifted.Blocks[lifted.Blocks[0].Exit.Edges[0].Target];
		LiftedBlock whenWrong = lifted.Blocks[lifted.Blocks[0].Exit.Edges[1].Target];

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(3);
			await Assert.That(lifted.Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Branch);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(isUnit);
			await Assert.That(whenRight.KnownConditions.SequenceEqual([isUnit])).IsTrue();
			await Assert.That(whenRight.KnownNonNull.Contains(Self)).IsTrue();
			await Assert.That(whenRight.Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, whenRight.Index, [], []).Load(Terms.FieldAddress(Self, Game.FindField("Unit", "health")), Game.Int32));
			await Assert.That(whenWrong.KnownConditions).IsEmpty();
			await Assert.That(whenWrong.KnownNonNull.Contains(Self)).IsFalse();
			await Assert.That(lifted.Blocks.SelectMany(b => b.Effects)).IsEmpty();
		}
	}

	/// <summary>
	/// <c>return x as Unit;</c>
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ATestGivesTheObjectOrNull(bool isNullTestedFirst)
	{
		LiftedMethod lifted = Lift(Game.Unit, c =>
		{
			Label isOther = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			if (isNullTestedFirst)
			{
				c.test(rcx, rcx);
				c.je(isOther);
				LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			}
			else
			{
				LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
				c.test(rcx, rcx);
				c.je(isOther);
			}
			CompareAncestors(c, isOther);
			c.mov(rax, rcx);
			c.jmp(isDone);
			c.Label(ref isOther);
			c.mov(eax, 0);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects).IsEmpty();
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null()));
		}
	}

	/// <summary>
	/// <c>return mode.ToString();</c>: the object is on the stack. It has the class, a lock that is no address, and the value.
	/// </summary>
	[Test]
	[Arguments(-1)]
	[Arguments(0)]
	public async Task AnObjectOnTheStackIsABox(int monitor)
	{
		ManagedType mode = Game.FindType("Mode");
		ManagedMethod toString = Game.AddTextMethods().OfEnum;
		harness.Binary.AddMethod(toString);
		void Assemble(Assembler c)
		{
			c.push(rbx);
			c.sub(rsp, 0x40);
			c.mov(ebx, ecx);
			harness.LoadMetadata(c, [mode]);
			LifterHarness.LoadGlobal(c, rax, harness.Binary.GetSlot(mode));
			c.lea(rcx, __[rsp + 0x20]);
			c.mov(__qword_ptr[rsp + 0x20], rax);
			c.mov(__qword_ptr[rsp + 0x28], monitor);
			c.mov(__byte_ptr[rsp + 0x30], bl);
			c.xor(edx, edx);
			c.call(harness.Binary.GetAddress(toString)!.Value);
			c.add(rsp, 0x40);
			c.pop(rbx);
			c.ret();
		}

		ManagedMethod method = harness.AddStaticMethod("Run", Game.Model.StringType, mode);
		if (monitor == 0)
		{
			await Assert.That(harness.FindReason(method, Assemble)).IsNotNull().Because("that could be any structure");
			return;
		}
		LiftedMethod lifted = harness.Lift(method, Assemble);
		EffectRecorder expected = new(Terms, 0, [], []);
		Term box = expected.Box(0, mode, Terms.Argument(0, mode), ObjectType);
		expected.Call(0, toString, [box]);
		await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(2);
		await Assert.That(lifted.Blocks[0].Effects.Zip(expected.Effects, (a, b) => a.IsSameAs(b)).All(s => s)).IsTrue();
	}

	/// <summary>
	/// <c>return (x as Unit).health;</c>, where a helper makes the test and the result is compared with null.
	/// </summary>
	[Test]
	public async Task TheResultOfTheHelperCanBeChecked()
	{
		LiftedMethod lifted = Lift(Game.Int32, c =>
		{
			Label isNull = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			c.call(harness.Binary.GetHelper(HelperRole.IsInstance));
			c.test(rax, rax);
			c.je(isNull);
			c.mov(eax, __dword_ptr[rax + 0x10]);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[0]).IsSameReferenceAs(Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null()));
		}
	}

	/// <summary>
	/// <c>return x is Unit;</c>, where the method asks the runtime about the two classes.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheRuntimeCanCompareTheClasses(bool isInOrder)
	{
		void Assemble(Assembler c)
		{
			Label isDone = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			c.xor(eax, eax);
			c.test(rcx, rcx);
			c.je(isDone);
			AssemblerRegister64 type = isInOrder ? rcx : rdx;
			c.mov(isInOrder ? rdx : rcx, __qword_ptr[rcx]);
			LifterHarness.LoadGlobal(c, type, harness.Binary.GetSlot(Game.Unit));
			c.call(harness.Binary.GetHelper(HelperRole.IsAssignableFrom));
			c.test(al, al);
			c.setne(al);
			c.movzx(eax, al);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
		}

		if (isInOrder)
		{
			LiftedMethod lifted = Lift(Game.Boolean, Assemble);
			await Assert.That(lifted.Blocks.SelectMany(b => b.Effects)).IsEmpty();
			await Assert.That(lifted.Blocks.Any(b => b.Exit.Value == Terms.ZeroExtend(Terms.IsInstance(Self, Game.Unit), 8))).IsTrue();
		}
		else
		{
			await Assert.That(FindReason(Game.Boolean, Assemble)).IsEqualTo(StubReason.TypeTest).Because("no source asks whether a unit is of the class of the object");
		}
	}

	/// <summary>
	/// <c>return x as Unit;</c>, where the result of the test is a number in the register that had the depth of the class.
	/// </summary>
	[Test]
	[Arguments(1, 0)]
	[Arguments(0, 1)]
	public async Task ATestCanGoThroughANumber(int whenRight, int whenWrong)
	{
		LiftedMethod lifted = Lift(Game.Unit, c =>
		{
			Label isDone = c.CreateLabel();
			TestToNumber(c, whenRight, whenWrong, isDone);
			c.xor(eax, eax);
			c.test(r8b, r8b);
			c.cmovne(rax, rcx);
			c.add(rsp, 0x28);
			c.ret();
			c.Label(ref isDone);
			c.xor(eax, eax);
			c.add(rsp, 0x28);
			c.ret();
		});
		Term isUnit = Terms.IsInstance(Self, Game.Unit);
		LiftedBlock whenObject = lifted.Blocks[lifted.Blocks[0].Exit.Edges.Select(e => e.Target).Single(t => lifted.Blocks[t].KnownNonNull.Contains(Self))];

		await Assert.That(whenObject.Exit.Value).IsSameReferenceAs(whenRight == 1 ? Terms.IfThenElse(isUnit, Self, Terms.Null()) : Terms.IfThenElse(isUnit, Terms.Null(), Self));
	}

	/// <summary>
	/// <c>return x as Unit ?? Create();</c>. Behind the branch it is certain that the object is a <c>Unit</c>, but only the choice says so.
	/// </summary>
	[Test]
	public async Task ACastKeepsItsTypeBehindABranch()
	{
		ManagedMethod create = harness.AddStaticMethod("Create", Game.Unit);
		harness.Binary.AddMethod(create);
		LiftedMethod lifted = Lift(Game.Unit, c =>
		{
			Label isOther = c.CreateLabel();
			Label isTested = c.CreateLabel();
			Label isChosen = c.CreateLabel();
			Label isFound = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			c.mov(rax, rcx);
			c.test(rax, rax);
			// If the object is null, its register is the result of the cast.
			c.je(isChosen);
			CompareAncestors(c, isOther);
			c.mov(r8b, 1);
			c.jmp(isTested);
			c.Label(ref isOther);
			c.mov(r8b, 0);
			c.Label(ref isTested);
			c.xor(eax, eax);
			c.test(r8b, r8b);
			c.cmovne(rax, rcx);
			c.Label(ref isChosen);
			c.test(rax, rax);
			c.jne(isFound);
			c.call(harness.Binary.GetAddress(create)!.Value);
			c.Label(ref isFound);
			c.add(rsp, 0x28);
			c.ret();
		});
		Term cast = Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null());
		Term[] results = [.. lifted.Blocks.SelectMany(b => b.Exit.Edges.SelectMany(e => e.Arguments)), .. lifted.Blocks.Select(b => b.Exit.Value).OfType<Term>()];

		using (Assert.Multiple())
		{
			await Assert.That(results.Contains(cast)).IsTrue();
			await Assert.That(results.Contains(Self)).IsFalse().Because("the argument is only an object");
		}
	}

	/// <summary>
	/// <c>return x is Unit ? 5 : x == null ? 1 : 0;</c>, where the last comparison is before the branch that two ways take.
	/// </summary>
	[Test]
	public async Task AComparisonIsKnownWhereTwoWaysMeetIfBothHaveMadeIt()
	{
		LiftedMethod Assemble(bool isSame)
		{
			return Lift(Game.Int32, c =>
			{
				Label isDone = c.CreateLabel();
				Label isOther = c.CreateLabel();
				TestToNumber(c, 1, 0, isDone);
				c.test(r8b, r8b);
				c.je(isOther);
				c.mov(eax, 5);
				c.add(rsp, 0x28);
				c.ret();
				c.Label(ref isOther);
				if (isSame)
				{
					c.test(rcx, rcx);
				}
				else
				{
					c.cmp(rcx, 1);
				}
				c.Label(ref isDone);
				c.mov(eax, 0);
				c.sete(al);
				c.add(rsp, 0x28);
				c.ret();
			});
		}

		LiftedMethod lifted = Assemble(true);
		LiftedBlock last = lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Return && !b.Exit.Value!.IsConstant);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.IsInstance(Self, Game.Unit));
			await Assert.That(last.Exit.Value).IsSameReferenceAs(Terms.ZeroExtend(Terms.IsZero(Self), 32));
			await Assert.That(() => Assemble(false)).Throws<StubException>().Because("the two ways have compared something else");
		}
	}

	/// <summary>
	/// <c>if (unit == null) { unit = (Unit)x; } return unit.health;</c>
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AnObjectHasTheTypeOfACastWhereTwoWaysMeet(bool isCast)
	{
		ManagedMethod method = harness.AddStaticMethod("Choose", Game.Int32, Game.Model.ObjectType, Game.Unit);
		void Assemble(Assembler c)
		{
			Label isOther = c.CreateLabel();
			Label isNull = c.CreateLabel();
			Label isThere = c.CreateLabel();
			c.push(rbx);
			c.push(rdi);
			c.sub(rsp, 0x28);
			c.mov(rdi, rcx);
			c.mov(rbx, rdx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.test(rbx, rbx);
			c.jne(isThere);
			c.mov(rcx, rdi);
			if (isCast)
			{
				c.test(rcx, rcx);
				c.je(isNull);
				LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
				CompareAncestors(c, isOther);
			}
			c.mov(rbx, rcx);
			c.Label(ref isThere);
			c.test(rbx, rbx);
			c.je(isNull);
			c.mov(eax, __dword_ptr[rbx + 0x10]);
			c.add(rsp, 0x28);
			c.pop(rdi);
			c.pop(rbx);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
			c.Label(ref isOther);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowInvalidCast));
			c.int3();
		}

		if (isCast)
		{
			LiftedMethod lifted = harness.Lift(method, Assemble);
			Term parameter = lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Return).Parameters.Single();

			await Assert.That(parameter.Type).IsSameReferenceAs(Game.Unit);
		}
		else
		{
			await Assert.That(harness.FindReason(method, Assemble)).IsNotNull().Because("nothing says that the object is a unit");
		}
	}

	/// <summary>
	/// <c>return x as Unit;</c>, where only the depths are compared with a branch.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TheClassesCanBeComparedWithoutABranch(bool isRight)
	{
		void Assemble(Assembler c)
		{
			Label isDone = c.CreateLabel();
			Label isDeep = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			c.xor(eax, eax);
			c.test(rcx, rcx);
			c.je(isDone);
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			c.mov(r9, __qword_ptr[rcx]);
			c.movzx(r8d, __byte_ptr[rdx + Depth]);
			c.cmp(__byte_ptr[r9 + Depth], r8b);
			c.jae(isDeep);
			c.xor(eax, eax);
			c.jmp(isDone);
			c.Label(ref isDeep);
			c.mov(r9, __qword_ptr[r9 + Hierarchy]);
			c.xor(eax, eax);
			c.cmp(__qword_ptr[r9 + r8 * 8 - 8], rdx);
			if (isRight)
			{
				c.cmove(rax, rcx);
			}
			else
			{
				c.cmovne(rax, rcx);
			}
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
		}

		if (isRight)
		{
			LiftedMethod lifted = Lift(Game.Unit, Assemble);
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null()));
		}
		else
		{
			await Assert.That(FindReason(Game.Unit, Assemble)).IsNotNull().Because("no source gives the object only if it is of another class, but only sometimes");
		}
	}

	/// <summary>
	/// <c>if (Check()) { return x as Unit; } return null;</c>, where the result of the call is still in the register that the test uses for
	/// its own answer. Nobody needs it any more, so it must not matter that the ways through the test leave something else there.
	/// </summary>
	[Test]
	public async Task AForgottenResultDoesNotDisturbATest()
	{
		ManagedMethod check = harness.AddStaticMethod("Check", Game.Boolean);
		harness.Binary.AddMethod(check);
		LiftedMethod lifted = Lift(Game.Unit, c =>
		{
			Label isNothing = c.CreateLabel();
			Label isObject = c.CreateLabel();
			Label isOther = c.CreateLabel();
			Label isTested = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			c.call(harness.Binary.GetAddress(check)!.Value);
			c.test(al, al);
			c.je(isNothing);
			c.test(rbx, rbx);
			c.jne(isObject);
			c.xor(edx, edx);
			c.jmp(isDone);
			c.Label(ref isObject);
			LifterHarness.LoadGlobal(c, r10, harness.Binary.GetSlot(Game.Unit));
			c.mov(r9, __qword_ptr[rbx]);
			c.movzx(eax, __byte_ptr[r10 + Depth]);
			c.cmp(__byte_ptr[r9 + Depth], al);
			c.jb(isOther);
			c.movzx(ecx, al);
			c.mov(rax, __qword_ptr[r9 + Hierarchy]);
			c.cmp(__qword_ptr[rax + rcx * 8 - 8], r10);
			c.jne(isOther);
			c.mov(al, 1);
			c.jmp(isTested);
			c.Label(ref isOther);
			c.xor(al, al);
			c.Label(ref isTested);
			c.xor(edx, edx);
			c.test(al, al);
			c.cmovne(rdx, rbx);
			c.Label(ref isDone);
			c.mov(rax, rdx);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
			c.Label(ref isNothing);
			c.xor(eax, eax);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
		});

		await Assert.That(lifted.Blocks.Any(b => b.Exit.Value == Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null()))).IsTrue();
	}

	/// <summary>
	/// <c>return x as Unit;</c>, where the class is sealed.
	/// </summary>
	[Test]
	public async Task ASealedClassIsComparedDirectly()
	{
		Game.Unit.Definition!.IsSealed = true;
		LiftedMethod lifted = Lift(Game.Unit, c => CompareDirectly(c));
		Game.Unit.Definition!.IsSealed = false;
		StubReason? open = FindReason(Game.Unit, c => CompareDirectly(c));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects).IsEmpty();
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.IfThenElse(Terms.IsInstance(Self, Game.Unit), Self, Terms.Null()));
			await Assert.That(open).IsNotNull().Because("an object of a derived class is an instance, too");
		}
	}

	[Test]
	public async Task TheFunctionOfTheRuntimeTestsAnyType()
	{
		LiftedMethod lifted = Lift(Game.Boolean, c =>
		{
			c.sub(rsp, 0x28);
			c.mov(__qword_ptr[rsp + 0x30], rcx);
			harness.LoadMetadata(c, [Game.Unit]);
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
			c.mov(rcx, __qword_ptr[rsp + 0x30]);
			c.call(harness.Binary.GetHelper(HelperRole.IsInstance));
			c.test(rax, rax);
			c.setne(al);
			c.add(rsp, 0x28);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.ZeroExtend(Terms.IsInstance(Self, Game.Unit), 8));
	}

	/// <summary>
	/// <c>return ((Point)x).Y;</c>
	/// </summary>
	[Test]
	public async Task AValueComesOutOfItsBox()
	{
		LiftedMethod lifted = Lift(Game.Int32, c => Unbox(c, Game.Point, true));
		Term isBoxed = Terms.IsBoxed(Self, Game.Point);
		Term address = Terms.FieldAddress(Terms.BoxedValueAddress(Self, Game.Point), Game.FindField("Point", "Y"));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[1].Arguments[0]).IsSameReferenceAs(Terms.Not(isBoxed));
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, 0, [], []).Load(address, Game.Int32));
			await Assert.That(FindReason(Game.Int32, c => Unbox(c, Game.Point, false))).IsNotNull().Because("the type of the box is not known");
		}
	}

	[Test]
	public async Task AValueGetsIntoABox()
	{
		LiftedMethod lifted = Lift(ObjectType, c => Box(c, Game.Point, true));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Box);
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments[0]).IsSameReferenceAs(Terms.Aggregate(Game.Point, [Terms.Constant(3, 32), Terms.Constant(4, 32)]));
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(lifted.Blocks[0].Effects[0].Result);
			await Assert.That(FindReason(ObjectType, c => Box(c, Game.Point, false))).IsEqualTo(StubReason.UndefinedValue).Because("one half of the value is missing");
			await Assert.That(FindReason(ObjectType, c => Box(c, Game.Unit, true))).IsEqualTo(StubReason.Boxing);
		}
	}

	[Test]
	public async Task AThrownObjectEndsTheMethod()
	{
		LiftedMethod lifted = Lift(Game.Int32, c =>
		{
			c.sub(rsp, 0x28);
			c.xor(edx, edx);
			c.call(harness.Binary.GetHelper(HelperRole.Throw));
			c.int3();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Throw);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Self);
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.NullCheck);
		}
	}

	private void Cast(Assembler c, HelperRole exception, int table)
	{
		Label isOther = c.CreateLabel();
		Label isNull = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(__qword_ptr[rsp + 0x30], rcx);
		harness.LoadMetadata(c, [Game.Unit]);
		c.mov(rcx, __qword_ptr[rsp + 0x30]);
		c.test(rcx, rcx);
		c.je(isNull);
		LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
		CompareAncestors(c, isOther, table);
		c.mov(eax, __dword_ptr[rcx + 0x10]);
		c.add(rsp, 0x28);
		c.ret();
		c.Label(ref isNull);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		c.int3();
		c.Label(ref isOther);
		c.call(harness.Binary.GetHelper(exception));
		c.int3();
	}

	/// <summary>
	/// Sets the lowest byte of r8 to one number for an instance and to another one for other objects, and jumps to a label for null.
	/// </summary>
	private void TestToNumber(Assembler c, int whenRight, int whenWrong, Label isNull)
	{
		Label isOther = c.CreateLabel();
		Label isTested = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(__qword_ptr[rsp + 0x30], rcx);
		harness.LoadMetadata(c, [Game.Unit]);
		c.mov(rcx, __qword_ptr[rsp + 0x30]);
		LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
		c.test(rcx, rcx);
		c.je(isNull);
		CompareAncestors(c, isOther);
		c.mov(r8b, (sbyte)whenRight);
		c.jmp(isTested);
		c.Label(ref isOther);
		c.mov(r8b, (sbyte)whenWrong);
		c.Label(ref isTested);
	}

	private static void CompareAncestors(Assembler c, Label isOther, int table = Hierarchy)
	{
		c.mov(r9, __qword_ptr[rcx]);
		c.movzx(eax, __byte_ptr[rdx + Depth]);
		c.cmp(__byte_ptr[r9 + Depth], al);
		c.jb(isOther);
		c.movzx(r8d, al);
		c.mov(rax, __qword_ptr[r9 + table]);
		c.cmp(__qword_ptr[rax + r8 * 8 - 8], rdx);
		c.jne(isOther);
	}

	/// <summary>
	/// Reads a field of the object if it has the right type. Otherwise a helper throws, or the method returns 7.
	/// </summary>
	private void Test(Assembler c, HelperRole? exception)
	{
		Label isOther = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(__qword_ptr[rsp + 0x30], rcx);
		harness.LoadMetadata(c, [Game.Unit]);
		c.mov(rcx, __qword_ptr[rsp + 0x30]);
		c.test(rcx, rcx);
		c.je(isOther);
		LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
		CompareAncestors(c, isOther);
		c.mov(eax, __dword_ptr[rcx + 0x10]);
		c.add(rsp, 0x28);
		c.ret();
		c.Label(ref isOther);
		if (exception is { } role)
		{
			c.call(harness.Binary.GetHelper(role));
			c.int3();
			return;
		}
		c.mov(eax, 7);
		c.add(rsp, 0x28);
		c.ret();
	}

	private void CompareDirectly(Assembler c)
	{
		Label isNull = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(__qword_ptr[rsp + 0x30], rcx);
		harness.LoadMetadata(c, [Game.Unit]);
		c.mov(rcx, __qword_ptr[rsp + 0x30]);
		LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(Game.Unit));
		c.xor(eax, eax);
		c.test(rcx, rcx);
		c.je(isNull);
		c.cmp(__qword_ptr[rcx], rdx);
		c.cmove(rax, rcx);
		c.Label(ref isNull);
		c.add(rsp, 0x28);
		c.ret();
	}

	private void Unbox(Assembler c, ManagedType type, bool isChecked)
	{
		Label isOther = c.CreateLabel();
		Label isNull = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.mov(__qword_ptr[rsp + 0x30], rcx);
		harness.LoadMetadata(c, [type]);
		c.mov(rcx, __qword_ptr[rsp + 0x30]);
		c.test(rcx, rcx);
		c.je(isNull);
		if (isChecked)
		{
			LifterHarness.LoadGlobal(c, rdx, harness.Binary.GetSlot(type));
			c.mov(rax, __qword_ptr[rcx]);
			c.mov(r8, __qword_ptr[rdx + 0x40]);
			c.cmp(__qword_ptr[rax + 0x40], r8);
			c.jne(isOther);
		}
		c.call(harness.Binary.GetHelper(HelperRole.Unbox));
		c.mov(eax, __dword_ptr[rax + 4]);
		c.add(rsp, 0x28);
		c.ret();
		c.Label(ref isNull);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		c.int3();
		c.Label(ref isOther);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowInvalidCast));
		c.int3();
	}

	private void Box(Assembler c, ManagedType type, bool isComplete)
	{
		c.sub(rsp, 0x38);
		harness.LoadMetadata(c, [type]);
		c.mov(__dword_ptr[rsp + 0x20], 3);
		if (isComplete)
		{
			c.mov(__dword_ptr[rsp + 0x24], 4);
		}
		c.lea(rdx, __[rsp + 0x20]);
		LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(type));
		c.call(harness.Binary.GetHelper(HelperRole.Box));
		c.add(rsp, 0x38);
		c.ret();
	}

	private LiftedMethod Lift(ManagedType returnType, Action<Assembler> assemble)
	{
		return harness.Lift(harness.AddStaticMethod("Run", returnType, ObjectType), assemble);
	}

	private StubReason? FindReason(ManagedType returnType, Action<Assembler> assemble)
	{
		return harness.FindReason(harness.AddStaticMethod("Run", returnType, ObjectType), assemble);
	}
}
