using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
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

	private void ReadElement(Assembler c, Action widen, Action read)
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
		Throw(c, isNull, isOutside);
	}

	private void Throw(Assembler c, Label isNull, Label isOutside)
	{
		c.Label(ref isNull);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowNullReference));
		c.int3();
		c.Label(ref isOutside);
		c.call(harness.Binary.GetHelper(HelperRole.ThrowIndexOutOfRange));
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
