using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Methods without branches in the shape that IL2CPP and the native compilers give them.
/// </summary>
/// <remarks>
/// Metadata guards, class initialization and null checks do branch, but the meaning of the method has one block.
/// </remarks>
internal static class SampleMethods
{
	internal const int HealthOffset = 0x10;
	internal const int AliveOffset = 0x14;
	internal const int TargetOffset = 0x28;
	internal const int SizeOffset = 8;
	internal const int StaticFieldsOffset = 184;
	private const int ConstructorFinishedOffset = 224;

	/// <summary>
	/// All samples, always in the same order.
	/// </summary>
	public static ImmutableArray<SampleMethod> GetAll(SampleGame game)
	{
		return
		[
			ObjectConstructor(game),
			EntityConstructor(game),
			UnitConstructor(game),
			GetHealth(game),
			SetHealth(game),
			IsAlive(game),
			Attack(game),
			GetCount(game),
			Spawn(game),
			Describe(game),
			Register(game),
			Enlist(game),
			Tick(game),
		];
	}

	/// <summary>
	/// <c>public Object() { }</c>
	/// </summary>
	private static SampleMethod ObjectConstructor(SampleGame game)
	{
		return new SampleMethod(game.ObjectConstructor,
			(assembler, binary) => assembler.ret(),
			(terms, recorder) => null,
			[new CilInstruction(CilOpCodes.Ret)]);
	}

	/// <summary>
	/// <c>public Entity() { }</c>, which calls the constructor of its base with a jump.
	/// </summary>
	private static SampleMethod EntityConstructor(SampleGame game)
	{
		return new SampleMethod(game.FindMethod("Entity", ".ctor"),
			(assembler, binary) =>
			{
				assembler.xor(Argument32(binary, 1), Argument32(binary, 1));
				assembler.jmp(binary.GetAddress(game.ObjectConstructor)!.Value);
			},
			(terms, recorder) => recorder.Call(0, game.ObjectConstructor, [terms.Argument(0, game.FindType("Entity"))], CalleeEvidence.SoleOwner),
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Call, game.ObjectConstructor.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public Unit() { }</c>, whose call of the empty base constructor was inlined away.
	/// </summary>
	private static SampleMethod UnitConstructor(SampleGame game)
	{
		return new SampleMethod(game.FindMethod("Unit", ".ctor"),
			(assembler, binary) => assembler.ret(),
			(terms, recorder) => null,
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Call, game.FindMethod("Entity", ".ctor").Definition),
				new CilInstruction(CilOpCodes.Ret),
			],
			1);
	}

	/// <summary>
	/// <c>public int GetHealth() { return health; }</c>
	/// </summary>
	private static SampleMethod GetHealth(SampleGame game)
	{
		ManagedField health = game.FindField("Unit", "health");
		return new SampleMethod(game.FindMethod("Unit", "GetHealth"),
			(assembler, binary) =>
			{
				assembler.mov(eax, __dword_ptr[Argument64(binary, 0) + HealthOffset]);
				assembler.ret();
			},
			(terms, recorder) => recorder.Load(terms.FieldAddress(terms.Argument(0, game.Unit), health), game.Int32),
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Ldfld, health.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public void SetHealth(int value) { health = value; }</c>
	/// </summary>
	private static SampleMethod SetHealth(SampleGame game)
	{
		ManagedField health = game.FindField("Unit", "health");
		return new SampleMethod(game.FindMethod("Unit", "SetHealth"),
			(assembler, binary) =>
			{
				assembler.mov(__dword_ptr[Argument64(binary, 0) + HealthOffset], Argument32(binary, 1));
				assembler.ret();
			},
			(terms, recorder) =>
			{
				recorder.Store(0, terms.FieldAddress(terms.Argument(0, game.Unit), health), game.Int32, terms.Argument(1, game.Int32));
				return null;
			},
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Ldarg_1),
				new CilInstruction(CilOpCodes.Stfld, health.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public bool IsAlive() { return alive; }</c>
	/// </summary>
	private static SampleMethod IsAlive(SampleGame game)
	{
		ManagedField alive = game.FindField("Unit", "alive");
		return new SampleMethod(game.FindMethod("Unit", "IsAlive"),
			(assembler, binary) =>
			{
				assembler.movzx(eax, __byte_ptr[Argument64(binary, 0) + AliveOffset]);
				assembler.ret();
			},
			(terms, recorder) => recorder.Load(terms.FieldAddress(terms.Argument(0, game.Unit), alive), game.Boolean),
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Ldfld, alive.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public void Attack(Unit other) { other.health -= 10; }</c>
	/// </summary>
	private static SampleMethod Attack(SampleGame game)
	{
		ManagedField health = game.FindField("Unit", "health");
		return new SampleMethod(game.FindMethod("Unit", "Attack"),
			(assembler, binary) =>
			{
				Label fail = assembler.CreateLabel();
				assembler.sub(rsp, 0x28);
				assembler.test(Argument64(binary, 1), Argument64(binary, 1));
				assembler.je(fail);
				assembler.add(__dword_ptr[Argument64(binary, 1) + HealthOffset], -10);
				assembler.add(rsp, 0x28);
				assembler.ret();
				assembler.Label(ref fail);
				assembler.call(binary.GetHelper(HelperRole.ThrowNullReference));
				assembler.int3();
			},
			(terms, recorder) =>
			{
				Term other = terms.Argument(1, game.Unit);
				Term address = terms.FieldAddress(other, health);
				recorder.CheckNotNull(0, other);
				recorder.Store(0, address, game.Int32, terms.Subtract(recorder.Load(address, game.Int32), terms.Constant(10, 32)));
				return null;
			},
			[
				new CilInstruction(CilOpCodes.Ldarg_1),
				new CilInstruction(CilOpCodes.Ldarg_1),
				new CilInstruction(CilOpCodes.Ldfld, health.Definition),
				new CilInstruction(CilOpCodes.Ldc_I4_S, (sbyte)10),
				new CilInstruction(CilOpCodes.Sub),
				new CilInstruction(CilOpCodes.Stfld, health.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public static int GetCount() { return count; }</c>, in a class without a static constructor.
	/// </summary>
	private static SampleMethod GetCount(SampleGame game)
	{
		ManagedField count = game.FindField("Unit", "count");
		return new SampleMethod(game.FindMethod("Unit", "GetCount"),
			(assembler, binary) =>
			{
				assembler.sub(rsp, 0x28);
				LoadMetadata(assembler, binary, binary.GetSlot(game.Unit));
				LoadGlobal(assembler, rax, binary.GetSlot(game.Unit));
				assembler.mov(rcx, __qword_ptr[rax + StaticFieldsOffset]);
				assembler.mov(eax, __dword_ptr[rcx]);
				assembler.add(rsp, 0x28);
				assembler.ret();
			},
			(terms, recorder) => recorder.Load(terms.FieldAddress(null, count), game.Int32),
			[
				new CilInstruction(CilOpCodes.Ldsfld, count.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public Unit Spawn() { return new Unit(); }</c>
	/// </summary>
	private static SampleMethod Spawn(SampleGame game)
	{
		ManagedMethod constructor = game.FindMethod("Unit", ".ctor");
		return new SampleMethod(game.FindMethod("Unit", "Spawn"),
			(assembler, binary) =>
			{
				assembler.push(rbx);
				assembler.sub(rsp, 0x20);
				LoadMetadata(assembler, binary, binary.GetSlot(game.Unit));
				LoadGlobal(assembler, Argument64(binary, 0), binary.GetSlot(game.Unit));
				assembler.call(binary.GetHelper(HelperRole.AllocateObject));
				assembler.mov(rbx, rax);
				assembler.mov(Argument64(binary, 0), rax);
				assembler.xor(Argument32(binary, 1), Argument32(binary, 1));
				assembler.call(binary.GetAddress(constructor)!.Value);
				assembler.mov(rax, rbx);
				assembler.add(rsp, 0x20);
				assembler.pop(rbx);
				assembler.ret();
			},
			(terms, recorder) =>
			{
				Term unit = recorder.Allocate(0, game.Unit);
				recorder.Call(0, constructor, [unit], CalleeEvidence.SoleOwner);
				return unit;
			},
			[
				new CilInstruction(CilOpCodes.Newobj, constructor.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public string Describe() { return "unit"; }</c>
	/// </summary>
	private static SampleMethod Describe(SampleGame game)
	{
		return new SampleMethod(game.FindMethod("Unit", "Describe"),
			(assembler, binary) =>
			{
				assembler.sub(rsp, 0x28);
				LoadMetadata(assembler, binary, binary.GetSlot("unit"));
				LoadGlobal(assembler, rax, binary.GetSlot("unit"));
				assembler.add(rsp, 0x28);
				assembler.ret();
			},
			(terms, recorder) => terms.StringLiteral("unit"),
			[
				new CilInstruction(CilOpCodes.Ldstr, "unit"),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public static void Register(Unit unit) { current = unit; }</c>, in a class with a static constructor.
	/// </summary>
	/// <remarks>
	/// The machine code initializes the class, but in IL that has happened before the method starts.
	/// </remarks>
	private static SampleMethod Register(SampleGame game)
	{
		ManagedField current = game.FindField("Registry", "current");
		return new SampleMethod(game.FindMethod("Registry", "Register"),
			(assembler, binary) =>
			{
				ulong slot = binary.GetSlot(game.Registry);
				assembler.push(rbx);
				assembler.sub(rsp, 0x20);
				assembler.mov(rbx, Argument64(binary, 0));
				LoadMetadata(assembler, binary, slot);
				InitializeClass(assembler, binary, slot);
				LoadGlobal(assembler, rax, slot);
				assembler.mov(Argument64(binary, 0), __qword_ptr[rax + StaticFieldsOffset]);
				assembler.mov(__qword_ptr[Argument64(binary, 0)], rbx);
				assembler.mov(Argument64(binary, 1), rbx);
				assembler.call(binary.GetHelper(HelperRole.WriteBarrier));
				assembler.add(rsp, 0x20);
				assembler.pop(rbx);
				assembler.ret();
			},
			(terms, recorder) =>
			{
				recorder.InitializeClass(0, game.Registry);
				recorder.Store(0, terms.FieldAddress(null, current), game.Unit, terms.Argument(0, game.Unit));
				return null;
			},
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Stsfld, current.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public void Enlist() { Registry.size = 1; }</c>, where the access to the static field initializes the other class.
	/// </summary>
	private static SampleMethod Enlist(SampleGame game)
	{
		ManagedField size = game.FindField("Registry", "size");
		return new SampleMethod(game.FindMethod("Unit", "Enlist"),
			(assembler, binary) =>
			{
				ulong slot = binary.GetSlot(game.Registry);
				assembler.sub(rsp, 0x28);
				LoadMetadata(assembler, binary, slot);
				InitializeClass(assembler, binary, slot);
				LoadGlobal(assembler, rax, slot);
				assembler.mov(rcx, __qword_ptr[rax + StaticFieldsOffset]);
				assembler.mov(__dword_ptr[rcx + SizeOffset], 1);
				assembler.add(rsp, 0x28);
				assembler.ret();
			},
			(terms, recorder) =>
			{
				recorder.InitializeClass(0, game.Registry);
				recorder.Store(0, terms.FieldAddress(null, size), game.Int32, terms.Constant(1, 32));
				return null;
			},
			[
				new CilInstruction(CilOpCodes.Ldc_I4_1),
				new CilInstruction(CilOpCodes.Stsfld, size.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// <c>public virtual void Tick() { SetHealth(5); }</c>, which ends with a jump.
	/// </summary>
	private static SampleMethod Tick(SampleGame game)
	{
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		return new SampleMethod(game.FindMethod("Unit", "Tick"),
			(assembler, binary) =>
			{
				assembler.mov(Argument32(binary, 1), 5);
				assembler.xor(Argument32(binary, 2), Argument32(binary, 2));
				assembler.jmp(binary.GetAddress(setHealth)!.Value);
			},
			(terms, recorder) => recorder.Call(0, setHealth, [terms.Argument(0, game.Unit), terms.Constant(5, 32)], CalleeEvidence.SoleOwner),
			[
				new CilInstruction(CilOpCodes.Ldarg_0),
				new CilInstruction(CilOpCodes.Ldc_I4_5),
				new CilInstruction(CilOpCodes.Call, setHealth.Definition),
				new CilInstruction(CilOpCodes.Ret),
			]);
	}

	/// <summary>
	/// Loads a metadata usage the first time the method runs.
	/// </summary>
	internal static void LoadMetadata(Assembler assembler, SampleBinary binary, ulong slot)
	{
		Label loaded = assembler.CreateLabel();
		assembler.AddInstruction(Instruction.Create(Code.Cmp_rm8_imm8, Global(binary.GuardFlag), 0));
		assembler.jne(loaded);
		assembler.AddInstruction(Instruction.Create(Code.Lea_r64_m, Argument64(binary, 0), Global(slot)));
		assembler.call(binary.GetHelper(HelperRole.InitializeMetadata));
		assembler.AddInstruction(Instruction.Create(Code.Mov_rm8_imm8, Global(binary.GuardFlag), 1));
		assembler.Label(ref loaded);
	}

	/// <summary>
	/// Runs the static constructor of a class if it has not run yet.
	/// </summary>
	internal static void InitializeClass(Assembler assembler, SampleBinary binary, ulong slot)
	{
		Label ready = assembler.CreateLabel();
		LoadGlobal(assembler, Argument64(binary, 0), slot);
		assembler.cmp(__dword_ptr[Argument64(binary, 0) + ConstructorFinishedOffset], 0);
		assembler.jne(ready);
		assembler.call(binary.GetHelper(HelperRole.InitializeClass));
		assembler.Label(ref ready);
	}

	internal static void LoadGlobal(Assembler assembler, AssemblerRegister64 register, ulong address)
	{
		assembler.AddInstruction(Instruction.Create(Code.Mov_r64_rm64, register, Global(address)));
	}

	/// <summary>
	/// A global variable, which the code reaches relative to itself.
	/// </summary>
	private static MemoryOperand Global(ulong address)
	{
		return new MemoryOperand(Iced.Intel.Register.RIP, (long)address, 8);
	}

	internal static AssemblerRegister64 Argument64(SampleBinary binary, int index)
	{
		return binary.Platform is NativePlatform.Windows
			? index switch { 0 => rcx, 1 => rdx, _ => r8 }
			: index switch { 0 => rdi, 1 => rsi, _ => rdx };
	}

	internal static AssemblerRegister32 Argument32(SampleBinary binary, int index)
	{
		return binary.Platform is NativePlatform.Windows
			? index switch { 0 => ecx, 1 => edx, _ => r8d }
			: index switch { 0 => edi, 1 => esi, _ => edx };
	}
}
