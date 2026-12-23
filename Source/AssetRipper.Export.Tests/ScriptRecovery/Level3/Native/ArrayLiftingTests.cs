using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// How addresses inside arrays become elements.
/// </summary>
internal class ArrayLiftingTests
{
	private const ulong Function = 0x180009000;
	private const int FunctionSize = 0x100;
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	[Test]
	public async Task AnElementIsReadBehindItsChecks()
	{
		ManagedMethod method = AddMethod("Read", Game.Int32, Game.Model.GetArrayType(Game.Int32), Game.Int32);
		LiftedMethod lifted = Lift(method, c => ReadElement(c, () => c.movsxd(rax, edx), () => c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x20])));
		Term array = Terms.Argument(0, Game.Model.GetArrayType(Game.Int32));
		Term index = Terms.Argument(1, Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[1].Arguments[0]).IsSameReferenceAs(Terms.IsOutOfRange(array, index));
			await Assert.That(lifted.Blocks[0].Effects[1].Exception).IsEqualTo(RuntimeException.IndexOutOfRange);
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(new EffectRecorder(Terms, 0, [], []).Load(Terms.ElementAddress(array, index, Game.Int32), Game.Int32));
		}
	}

	/// <summary>
	/// The index of the machine code has 64 bits. It is only that of IL if both are the same number.
	/// </summary>
	[Test]
	public async Task AnIndexMustBeTheSameNumberInBothWidths()
	{
		ManagedMethod method = AddMethod("Read", Game.Int32, Game.Model.GetArrayType(Game.Int32), Game.Int32);
		LiftedMethod zeroExtended = Lift(method, c => ReadElement(c, () => c.mov(eax, edx), () => c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x20])));
		LiftedMethod next = Lift(method, c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.lea(eax, __[rdx + 1]);
			c.cmp(eax, __dword_ptr[rcx + 0x18]);
			c.jae(isOutside);
			c.movsxd(rax, edx);
			c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x24]);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});
		StubReason? unchecked_ = FindReason(method, c =>
		{
			c.mov(eax, edx);
			c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x20]);
			c.ret();
		});
		StubReason? wrapped = FindReason(method, c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.lea(eax, __[rdx + 1]);
			c.cmp(eax, __dword_ptr[rcx + 0x18]);
			c.jae(isOutside);
			c.mov(eax, edx);
			c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x24]);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});
		Term array = Terms.Argument(0, Game.Model.GetArrayType(Game.Int32));
		Term index = Terms.Argument(1, Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(zeroExtended.Blocks[0].Exit.Value!.Arguments[1]).IsSameReferenceAs(Terms.ElementAddress(array, index, Game.Int32));
			await Assert.That(next.Blocks[0].Exit.Value!.Arguments[1]).IsSameReferenceAs(Terms.ElementAddress(array, Terms.Add(index, Terms.Constant(1, 32)), Game.Int32));
			await Assert.That(unchecked_).IsEqualTo(StubReason.ArrayAccess);
			await Assert.That(wrapped).IsEqualTo(StubReason.ArrayAccess).Because("for -1 it reads 2^32 elements further");
		}
	}

	[Test]
	public async Task AFieldOfAStructureInAnArrayHasAPath()
	{
		ManagedMethod method = AddMethod("ReadY", Game.Int32, Game.Model.GetArrayType(Game.Point), Game.Int32);
		LiftedMethod lifted = Lift(method, c => ReadElement(c, () => c.movsxd(rax, edx), () => c.mov(eax, __dword_ptr[rcx + rax * 8 + 0x24])));
		StubReason? between = FindReason(method, c => ReadElement(c, () => c.movsxd(rax, edx), () => c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x24])));
		StubReason? two = FindReason(method, c => ReadElement(c, () => c.movsxd(rax, edx), () => c.mov(rax, __qword_ptr[rcx + rax * 8 + 0x24])));
		Term element = Terms.ElementAddress(Terms.Argument(0, Game.Model.GetArrayType(Game.Point)), Terms.Argument(1, Game.Int32), Game.Point);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Value!.Arguments[1]).IsSameReferenceAs(Terms.FieldAddress(element, Game.FindField("Point", "Y")));
			await Assert.That(between).IsEqualTo(StubReason.ArrayAccess).Because("half of an index is no index");
			await Assert.That(two).IsEqualTo(StubReason.ArrayAccess).Because("it reads the next element, too");
		}
	}

	[Test]
	public async Task ANewArrayIsFilledWithConstants()
	{
		ManagedType arrayType = Game.Model.GetArrayType(Game.Int32);
		LiftedMethod lifted = Lift(AddMethod("Create", arrayType), c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			c.sub(rsp, 0x28);
			harness.LoadMetadata(c, [arrayType]);
			LifterHarness.LoadGlobal(c, rcx, harness.Binary.GetSlot(arrayType));
			c.mov(edx, 2);
			c.call(harness.Binary.GetHelper(HelperRole.AllocateArray));
			c.test(rax, rax);
			c.je(isNull);
			c.cmp(__dword_ptr[rax + 0x18], 0);
			c.jbe(isOutside);
			c.mov(__dword_ptr[rax + 0x20], 5);
			c.cmp(__dword_ptr[rax + 0x18], 1);
			c.jbe(isOutside);
			c.mov(__dword_ptr[rax + 0x24], 7);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});
		Effect[] effects = [.. lifted.Blocks[0].Effects];
		Term array = lifted.Blocks[0].Exit.Value!;

		using (Assert.Multiple())
		{
			await Assert.That(effects.Select(e => e.Kind).SequenceEqual([EffectKind.AllocateArray, EffectKind.ThrowIf, EffectKind.Store, EffectKind.ThrowIf, EffectKind.Store])).IsTrue();
			await Assert.That(effects[0].Arguments[0]).IsSameReferenceAs(Terms.Constant(2, 32));
			await Assert.That(effects[2].Arguments[0]).IsSameReferenceAs(Terms.ElementAddress(array, Terms.Constant(0, 32), Game.Int32));
			await Assert.That(effects[4].Arguments[0]).IsSameReferenceAs(Terms.ElementAddress(array, Terms.Constant(1, 32), Game.Int32));
			await Assert.That(array.Type).IsSameReferenceAs(arrayType);
		}
	}

	[Test]
	public async Task TheLengthHasNoSign()
	{
		LiftedMethod lifted = Lift(AddMethod("Count", Game.Int32, Game.Model.GetArrayType(Game.Int32)), c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x18]);
			c.ret();
		});

		await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.ArrayLength(Terms.Argument(0, Game.Model.GetArrayType(Game.Int32))));
	}

	/// <summary>
	/// <c>array[index] = value</c> for a class that has derived ones: the object is compared with the elements that the array really has.
	/// </summary>
	[Test]
	public async Task AStoredReferenceIsCompared()
	{
		LiftedMethod lifted = Lift(AddStore(), c => StoreReference(c, HelperRole.ThrowArrayTypeMismatch, false));
		Term array = Terms.Argument(0, Game.Model.GetArrayType(Game.Unit));
		Term value = Terms.Argument(2, Game.Unit);
		Term isWrong = Terms.And(Terms.Not(Terms.IsZero(value)), Terms.Not(Terms.FitsArray(value, array)));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.ThrowIf, EffectKind.ThrowIf, EffectKind.Store])).IsTrue();
			await Assert.That(lifted.Blocks[0].Effects[1].Arguments[0]).IsSameReferenceAs(isWrong);
			await Assert.That(lifted.Blocks[0].Effects[1].Exception).IsEqualTo(RuntimeException.ArrayTypeMismatch);
			await Assert.That(FindReason(AddStore(), c => StoreReference(c, HelperRole.ThrowInvalidCast, false))).IsEqualTo(StubReason.TypeTest).Because("it throws something else");
		}
	}

	[Test]
	public async Task ACheckBehindAnotherEffectStaysInItsBlock()
	{
		LiftedMethod lifted = Lift(AddStore(), c => StoreReference(c, HelperRole.ThrowArrayTypeMismatch, true));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(3);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck])).IsTrue();
			await Assert.That(lifted.Blocks[1].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(lifted.Blocks[2].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ThrowIf, EffectKind.Store])).IsTrue();
		}
	}

	/// <summary>
	/// Unity 2019 creates the exception for an index first, too.
	/// </summary>
	[Test]
	public async Task TheExceptionOfAnIndexCanBeCreatedFirst()
	{
		ManagedMethod method = AddMethod("ReadOne", Game.Int32, Game.Model.GetArrayType(Game.Int32), Game.Int32);

		void Assemble(Assembler c, HelperRole create, bool isThrown)
		{
			ReadElement(c, () => c.movsxd(rax, edx), () => c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x20]), () =>
			{
				c.call(harness.Binary.GetHelper(create));
				if (isThrown)
				{
					c.mov(rcx, rax);
				}
				c.xor(edx, edx);
				c.call(harness.Binary.GetHelper(HelperRole.Throw));
			});
		}

		LiftedMethod lifted = Lift(method, c => Assemble(c, HelperRole.CreateIndexOutOfRange, true));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects[1].Exception).IsEqualTo(RuntimeException.IndexOutOfRange);
			await Assert.That(FindReason(method, c => Assemble(c, HelperRole.CreateArrayTypeMismatch, true))).IsNotNull().Because("another exception is thrown");
			await Assert.That(FindReason(method, c => Assemble(c, HelperRole.CreateIndexOutOfRange, false))).IsNotNull().Because("something else is thrown");
		}
	}

	/// <summary>
	/// The generated code has no helper that throws this exception. It creates the object and throws that.
	/// </summary>
	[Test]
	[Arguments(true, false)]
	[Arguments(true, true)]
	[Arguments(false, false)]
	public async Task TheExceptionOfAStoreCanBeCreatedFirst(bool isPassedOn, bool isMovedTwice)
	{
		void Assemble(Assembler c)
		{
			StoreReference(c, () =>
			{
				c.call(harness.Binary.GetHelper(HelperRole.CreateArrayTypeMismatch));
				if (isMovedTwice)
				{
					c.mov(rbx, rax);
					c.xor(eax, eax);
					c.mov(rcx, rbx);
				}
				else if (isPassedOn)
				{
					c.mov(rcx, rax);
				}
				c.xor(edx, edx);
				c.call(harness.Binary.GetHelper(HelperRole.Throw));
			}, false);
		}

		if (isPassedOn)
		{
			LiftedMethod lifted = Lift(AddStore(), Assemble);
			await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects[1].Exception).IsEqualTo(RuntimeException.ArrayTypeMismatch);
		}
		else
		{
			await Assert.That(FindReason(AddStore(), Assemble)).IsNotNull().Because("something else is thrown");
		}
	}

	/// <summary>
	/// <c>int x = numbers[index]; if (flag) { numbers[index] = 1; } return numbers[index];</c>
	/// </summary>
	[Test]
	public async Task AnIndexIsCheckedOnceForAllBlocks()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		LiftedMethod lifted = Lift(AddMethod("Run", Game.Int32, numbers, Game.Int32, Game.Boolean), c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			Label isDone = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.cmp(edx, __dword_ptr[rcx + 0x18]);
			c.jae(isOutside);
			c.movsxd(rax, edx);
			c.test(r8b, r8b);
			c.je(isDone);
			c.mov(__dword_ptr[rcx + rax * 4 + 0x20], 1);
			c.Label(ref isDone);
			c.mov(eax, __dword_ptr[rcx + rax * 4 + 0x20]);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});
		Term isInside = Terms.Not(Terms.IsOutOfRange(Terms.Argument(0, numbers), Terms.Argument(1, Game.Int32)));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Length).IsEqualTo(3);
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(lifted.Blocks[1].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store])).IsTrue();
			await Assert.That(lifted.Blocks[2].Effects).IsEmpty();
			await Assert.That(string.Join("; ", lifted.Blocks[1].KnownConditions)).IsEqualTo(isInside.ToString());
			await Assert.That(lifted.Blocks[2].KnownConditions.SequenceEqual([isInside])).IsTrue();
		}
	}

	/// <summary>
	/// <c>numbers[index] = 5; return numbers.Length;</c>, where the store is in a function of its own.
	/// </summary>
	[Test]
	[Arguments(0, null)]
	[Arguments(1, null)]
	[Arguments(2, StubReason.UnknownNativeFunction)]
	public async Task AStoreCanBeInAFunctionOfItsOwn(int problem, StubReason? reason)
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		harness.UnwindTable = new FunctionTable();
		harness.SetImageCode(Function, c =>
		{
			Label isOutside = c.CreateLabel();
			Label isZero = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.cmp(edx, __dword_ptr[rcx + 0x18]);
			c.jae(isOutside);
			if (problem == 1)
			{
				// A branch of the function is no idiom, so the code of the function gets into the method.
				c.test(r8d, r8d);
				c.je(isZero);
				c.inc(r8d);
				c.Label(ref isZero);
			}
			c.movsxd(rax, edx);
			c.mov(__dword_ptr[rcx + rax * 4 + 0x20], r8d);
			c.add(rsp, problem == 2 ? 0x20 : 0x28);
			c.ret();
			c.Label(ref isOutside);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowIndexOutOfRange));
			for (int i = 0; i < FunctionSize; i++)
			{
				c.int3();
			}
		});
		void Assemble(Assembler c)
		{
			Label isNull = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 0x20);
			c.mov(rbx, rcx);
			c.test(rcx, rcx);
			c.je(isNull);
			if (problem == 1)
			{
				c.mov(r8d, edx);
			}
			else
			{
				c.mov(r8d, 5);
			}
			c.call(Function);
			c.mov(eax, __dword_ptr[rbx + 0x18]);
			c.add(rsp, 0x20);
			c.pop(rbx);
			c.ret();
			c.Label(ref isNull);
			c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
			c.int3();
		}

		ManagedMethod method = AddMethod("Run", Game.Int32, numbers, Game.Int32);
		if (reason is not null)
		{
			await Assert.That(FindReason(method, Assemble)).IsEqualTo(reason);
			return;
		}
		LiftedMethod lifted = Lift(method, Assemble);
		Term array = Terms.Argument(0, numbers);
		if (problem == 1)
		{
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.IsZero(Terms.Argument(1, Game.Int32)));
			await Assert.That(lifted.Blocks[0].Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(lifted.Blocks[^1].Effects.Single().Kind).IsEqualTo(EffectKind.Store);
			return;
		}
		EffectRecorder expected = new(Terms, 0, [], []);
		expected.CheckNotNull(0, array);
		expected.CheckIndex(0, array, Terms.Argument(1, Game.Int32));
		expected.Store(0, Terms.ElementAddress(array, Terms.Argument(1, Game.Int32), Game.Int32), Game.Int32, Terms.Constant(5, 32));
		await Assert.That(lifted.Blocks.Length).IsEqualTo(1);
		await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(3);
		await Assert.That(lifted.Blocks[0].Effects.Zip(expected.Effects, (a, b) => a.IsSameAs(b)).All(s => s)).IsTrue();
	}

	private sealed class FunctionTable : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = address >= Function && address < Function + FunctionSize ? new UnwindEntry([new CodeRange(Function, FunctionSize)], false) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}

	/// <summary>
	/// <c>for (int i = 1; i &lt; count; i++) { numbers[i] = 5; }</c>, where the machine code counts the distance from the array, too.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task ADistanceThatGoesUpWithTheIndexIsTheIndex(bool isChecked)
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		void Assemble(Assembler c)
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			Label isDone = c.CreateLabel();
			Label next = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.mov(eax, 1);
			c.mov(r8d, 0x24);
			c.cmp(edx, 1);
			c.jle(isDone);
			c.Label(ref next);
			if (isChecked)
			{
				c.cmp(eax, __dword_ptr[rcx + 0x18]);
				c.jae(isOutside);
			}
			c.mov(__dword_ptr[rcx + r8], 5);
			c.inc(eax);
			c.add(r8, 4);
			c.cmp(eax, edx);
			c.jl(next);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		}

		if (!isChecked)
		{
			await Assert.That(FindReason(AddMethod("Run", null, numbers, Game.Int32), Assemble)).IsEqualTo(StubReason.ArrayAccess).Because("nothing says that the index does not overflow");
			return;
		}
		LiftedMethod lifted = Lift(AddMethod("Run", null, numbers, Game.Int32), Assemble);
		LiftedBlock loop = lifted.Blocks.Single(b => b.Exit.Edges.Any(e => e.Target == b.Index));

		using (Assert.Multiple())
		{
			await Assert.That(loop.Parameters.Length).IsEqualTo(1).Because("the distance is no variable");
			await Assert.That(loop.Effects[^1].Arguments[0]).IsSameReferenceAs(Terms.ElementAddress(Terms.Argument(0, numbers), loop.Parameters[0], Game.Int32));
		}
	}

	/// <summary>
	/// <c>for (int i = 0; i &lt; target.Length; i++) { target[i] = 5; }</c>, where the machine code reads the length only once.
	/// </summary>
	[Test]
	public async Task ALengthThatIsReadOnceIsStillTheLength()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		ManagedMethod find = AddMethod("Find", numbers);
		harness.Binary.AddMethod(find);
		LiftedMethod lifted = Lift(AddMethod("Run", null, numbers), c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			Label isDone = c.CreateLabel();
			Label next = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.call(harness.Binary.GetAddress(find)!.Value);
			c.mov(rcx, rax);
			c.xor(eax, eax);
			c.test(rcx, rcx);
			c.je(isNull);
			c.mov(edx, __dword_ptr[rcx + 0x18]);
			c.Label(ref next);
			c.cmp(eax, edx);
			c.jge(isDone);
			c.cmp(eax, edx);
			c.jae(isOutside);
			c.movsxd(r8, eax);
			c.mov(__dword_ptr[rcx + r8 * 4 + 0x20], 5);
			c.inc(eax);
			c.jmp(next);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});

		LiftedBlock body = lifted.Blocks.Single(b => b.Effects.Any(e => e.Kind is EffectKind.Store));
		Term array = body.Parameters.Single(p => p.IsReference);
		Term index = body.Parameters.Single(p => !p.IsReference);
		await Assert.That(body.Effects[0].Arguments[0]).IsSameReferenceAs(Terms.IsOutOfRange(array, index));
	}

	/// <summary>
	/// <c>for (int i = 0; i &lt; numbers.Length; i++) { numbers[i] = 5; }</c>, where the machine code counts with 64 bits.
	/// </summary>
	[Test]
	public async Task AWideCounterIsTheIndex()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		LiftedMethod lifted = Lift(AddMethod("Run", null, numbers), c =>
		{
			Label isNull = c.CreateLabel();
			Label isOutside = c.CreateLabel();
			Label isDone = c.CreateLabel();
			Label next = c.CreateLabel();
			c.sub(rsp, 0x28);
			c.test(rcx, rcx);
			c.je(isNull);
			c.xor(eax, eax);
			c.Label(ref next);
			c.mov(edx, __dword_ptr[rcx + 0x18]);
			c.cmp(rax, rdx);
			c.jge(isDone);
			c.cmp(eax, edx);
			c.jae(isOutside);
			c.mov(__dword_ptr[rcx + rax * 4 + 0x20], 5);
			c.inc(rax);
			c.jmp(next);
			c.Label(ref isDone);
			c.add(rsp, 0x28);
			c.ret();
			Throw(c, isNull, isOutside);
		});

		LiftedBlock body = lifted.Blocks.Single(b => b.Effects.Any(e => e.Kind is EffectKind.Store));
		await Assert.That(body.Parameters is [{ Width: 32 }]).IsTrue();
		await Assert.That(body.Effects[^1].Arguments[0]).IsSameReferenceAs(Terms.ElementAddress(Terms.Argument(0, numbers), body.Parameters[0], Game.Int32));
	}

	private ManagedMethod AddStore()
	{
		return AddMethod("Store", null, Game.Model.GetArrayType(Game.Unit), Game.Int32, Game.Unit);
	}

	private void StoreReference(Assembler c, HelperRole exception, bool isStoredFirst)
	{
		StoreReference(c, () => c.call(harness.Binary.GetHelper(exception)), isStoredFirst);
	}

	private void StoreReference(Assembler c, Action fail, bool isStoredFirst)
	{
		Label isNull = c.CreateLabel();
		Label isOutside = c.CreateLabel();
		Label isWrong = c.CreateLabel();
		Label isRight = c.CreateLabel();
		c.push(rbx);
		c.push(rsi);
		c.push(rdi);
		c.sub(rsp, 0x20);
		c.mov(rbx, rcx);
		c.mov(esi, edx);
		c.mov(rdi, r8);
		c.test(rcx, rcx);
		c.je(isNull);
		c.test(rdi, rdi);
		c.je(isRight);
		if (isStoredFirst)
		{
			c.mov(__dword_ptr[rdi + 0x10], 1);
		}
		c.mov(rdx, __qword_ptr[rbx]);
		c.mov(rcx, rdi);
		c.mov(rdx, __qword_ptr[rdx + 0x40]);
		c.call(harness.Binary.GetHelper(HelperRole.IsInstance));
		c.test(rax, rax);
		c.je(isWrong);
		c.Label(ref isRight);
		c.cmp(esi, __dword_ptr[rbx + 0x18]);
		c.jae(isOutside);
		c.movsxd(rax, esi);
		c.mov(__qword_ptr[rbx + rax * 8 + 0x20], rdi);
		c.add(rsp, 0x20);
		c.pop(rdi);
		c.pop(rsi);
		c.pop(rbx);
		c.ret();
		c.Label(ref isWrong);
		fail();
		c.int3();
		Throw(c, isNull, isOutside);
	}

	private void ReadElement(Assembler c, Action widen, Action read, Action? fail = null)
	{
		Label isNull = c.CreateLabel();
		Label isOutside = c.CreateLabel();
		c.sub(rsp, 0x28);
		c.test(rcx, rcx);
		c.je(isNull);
		c.cmp(edx, __dword_ptr[rcx + 0x18]);
		c.jae(isOutside);
		widen();
		read();
		c.add(rsp, 0x28);
		c.ret();
		Throw(c, isNull, isOutside, fail);
	}

	private void Throw(Assembler c, Label isNull, Label isOutside, Action? fail = null)
	{
		c.Label(ref isNull);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		c.int3();
		c.Label(ref isOutside);
		if (fail is null)
		{
			c.call(harness.Binary.GetHelper(HelperRole.ThrowIndexOutOfRange));
		}
		else
		{
			fail();
		}
		c.int3();
	}

	private ManagedMethod AddMethod(string name, ManagedType? returnType, params ManagedType[] parameters)
	{
		return harness.AddStaticMethod(name, returnType, parameters);
	}

	private LiftedMethod Lift(ManagedMethod method, Action<Assembler> assemble)
	{
		return harness.Lift(method, assemble);
	}

	private StubReason? FindReason(ManagedMethod method, Action<Assembler> assemble)
	{
		return harness.FindReason(method, assemble);
	}
}
