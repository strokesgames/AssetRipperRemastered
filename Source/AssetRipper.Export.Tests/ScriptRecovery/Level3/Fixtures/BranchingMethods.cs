using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;
using static AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures.SampleMethods;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Methods with branches and loops of their own, in the shape that the native compilers give them.
/// </summary>
internal static class BranchingMethods
{
	/// <summary>
	/// All samples, always in the same order.
	/// </summary>
	public static ImmutableArray<BranchingMethod> GetAll(SampleGame game)
	{
		return [Smaller(game), Strike(game), Score(game), AnyAlive(game), Clear(game), Sum(game), TotalHealth(game), Repeat(game)];
	}

	/// <summary>
	/// <c>static int Smaller(int value, int limit) { if (value &gt; limit) { return limit; } return value; }</c>, with two returns.
	/// </summary>
	public static BranchingMethod Smaller(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Smaller");
		return Create(method,
			(c, binary) =>
			{
				Label small = c.CreateLabel();
				c.cmp(Argument32(binary, 0), Argument32(binary, 1));
				c.jle(small);
				c.mov(eax, Argument32(binary, 1));
				c.ret();
				c.Label(ref small);
				c.mov(eax, Argument32(binary, 0));
				c.ret();
			},
			terms =>
			{
				Term value = terms.Argument(0, game.Int32);
				Term limit = terms.Argument(1, game.Int32);
				return
				[
					Block(terms, 0, [], [], r => BlockExit.Branch(terms.Not(terms.Less(true, limit, value)), new BlockEdge(2, []), new BlockEdge(1, []))),
					Block(terms, 1, [], [], r => BlockExit.Return(limit)),
					Block(terms, 2, [], [], r => BlockExit.Return(value)),
				];
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ble_S, 5),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret),
			],
			[],
			terms => [new CutPoint(0, 0, []), new CutPoint(1, 3, []), new CutPoint(2, 5, [])]);
	}

	/// <summary>
	/// <c>static void Strike(Unit unit) { if (unit != null &amp;&amp; unit.alive) { unit.SetHealth(5); } }</c>, with two conditions and a
	/// call that is a jump.
	/// </summary>
	public static BranchingMethod Strike(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Strike");
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");
		ManagedField alive = game.FindField("Unit", "alive");
		return Create(method,
			(c, binary) =>
			{
				Label end = c.CreateLabel();
				c.test(Argument64(binary, 0), Argument64(binary, 0));
				c.je(end);
				c.cmp(__byte_ptr[Argument64(binary, 0) + AliveOffset], 0);
				c.je(end);
				c.xor(Argument32(binary, 2), Argument32(binary, 2));
				c.mov(Argument32(binary, 1), 5);
				c.jmp(binary.GetAddress(setHealth)!.Value);
				c.Label(ref end);
				c.ret();
			},
			terms =>
			{
				Term unit = terms.Argument(0, game.Unit);
				return
				[
					Block(terms, 0, [], [], r => BlockExit.Branch(terms.IsZero(unit), new BlockEdge(3, []), new BlockEdge(1, []))),
					Block(terms, 1, [], [unit], r => BlockExit.Branch(terms.IsZero(r.Load(terms.FieldAddress(unit, alive), game.Boolean)), new BlockEdge(3, []), new BlockEdge(2, []))),
					Block(terms, 2, [], [unit], r =>
					{
						r.Call(0, setHealth, [unit, terms.Constant(5, 32)], CalleeEvidence.SoleOwner);
						return BlockExit.Return(null);
					}),
					Block(terms, 3, [], [], r => BlockExit.Return(null)),
				];
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 9),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, alive.Definition), new(CilOpCodes.Brfalse_S, 9),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Callvirt, setHealth.Definition), new(CilOpCodes.Ret),
				new(CilOpCodes.Ret),
			],
			[],
			terms => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 5, []), new CutPoint(3, 9, [])]);
	}

	/// <summary>
	/// <c>static int Score(Unit unit, bool half) { int s = unit.GetHealth(); if (half) { s -= 10; } else { s += 5; } return s * 3; }</c>,
	/// where two ways bring different values to the same place.
	/// </summary>
	public static BranchingMethod Score(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Score");
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		return Create(method,
			(c, binary) =>
			{
				Label fail = c.CreateLabel();
				Label other = c.CreateLabel();
				Label join = c.CreateLabel();
				c.push(rbx);
				c.sub(rsp, 0x20);
				c.mov(ebx, Argument32(binary, 1));
				c.test(Argument64(binary, 0), Argument64(binary, 0));
				c.je(fail);
				c.xor(Argument32(binary, 1), Argument32(binary, 1));
				c.call(binary.GetAddress(getHealth)!.Value);
				c.test(bl, bl);
				c.je(other);
				c.sub(eax, 10);
				c.jmp(join);
				c.Label(ref other);
				c.add(eax, 5);
				c.Label(ref join);
				c.lea(eax, __dword_ptr[rax + rax * 2]);
				c.add(rsp, 0x20);
				c.pop(rbx);
				c.ret();
				c.Label(ref fail);
				c.call(binary.GetHelper(HelperRole.ThrowNullReference));
				c.int3();
			},
			terms =>
			{
				Term unit = terms.Argument(0, game.Unit);
				Term first = terms.Symbol(1, 0, 32, game.Int32);
				Term second = terms.Symbol(2, 0, 32, game.Int32);
				Term sum = terms.Symbol(3, 0, 32, game.Int32);
				return
				[
					Block(terms, 0, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						Term health = r.Call(0, getHealth, [unit], CalleeEvidence.SoleOwner)!;
						return BlockExit.Branch(terms.IsZero(terms.Argument(1, game.Boolean)), new BlockEdge(2, [health]), new BlockEdge(1, [health]));
					}),
					Block(terms, 1, [first], [unit], r => BlockExit.Jump(new BlockEdge(3, [terms.Subtract(first, terms.Constant(10, 32))]))),
					Block(terms, 2, [second], [unit], r => BlockExit.Jump(new BlockEdge(3, [terms.Add(second, terms.Constant(5, 32))]))),
					Block(terms, 3, [sum], [unit], r => BlockExit.Return(terms.Scale(sum, 3))),
				];
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getHealth.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Brfalse_S, 10),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_S, (sbyte)10), new(CilOpCodes.Sub), new(CilOpCodes.Stloc_0), new(CilOpCodes.Br_S, 14),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Mul), new(CilOpCodes.Ret),
			],
			[game.Int32],
			terms =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 5, [new LocalBinding(0, terms.Symbol(1, 0, 32, game.Int32))]),
				new CutPoint(2, 10, [new LocalBinding(0, terms.Symbol(2, 0, 32, game.Int32))]),
				new CutPoint(3, 14, [new LocalBinding(0, terms.Symbol(3, 0, 32, game.Int32))]),
			]);
	}

	/// <summary>
	/// <c>static bool AnyAlive(Unit first, Unit second) { return first.alive || second.alive; }</c>, where a parameter of a block is a
	/// single bit because it certainly is 0 or 1.
	/// </summary>
	public static BranchingMethod AnyAlive(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "AnyAlive");
		ManagedField alive = game.FindField("Unit", "alive");
		return Create(method,
			(c, binary) =>
			{
				Label fail = c.CreateLabel();
				Label done = c.CreateLabel();
				c.sub(rsp, 0x28);
				c.test(Argument64(binary, 0), Argument64(binary, 0));
				c.je(fail);
				c.movzx(eax, __byte_ptr[Argument64(binary, 0) + AliveOffset]);
				c.test(al, al);
				c.jne(done);
				c.test(Argument64(binary, 1), Argument64(binary, 1));
				c.je(fail);
				c.movzx(eax, __byte_ptr[Argument64(binary, 1) + AliveOffset]);
				c.Label(ref done);
				c.add(rsp, 0x28);
				c.ret();
				c.Label(ref fail);
				c.call(binary.GetHelper(HelperRole.ThrowNullReference));
				c.int3();
			},
			terms =>
			{
				Term first = terms.Argument(0, game.Unit);
				Term second = terms.Argument(1, game.Unit);
				Term result = terms.Symbol(2, 0, 1, game.Boolean);
				return
				[
					Block(terms, 0, [], [], r =>
					{
						r.CheckNotNull(0, first);
						Term isAlive = terms.Truncate(r.Load(terms.FieldAddress(first, alive), game.Boolean), 1);
						return BlockExit.Branch(isAlive, new BlockEdge(2, [isAlive]), new BlockEdge(1, []));
					}),
					Block(terms, 1, [], [first], r =>
					{
						r.CheckNotNull(0, second);
						return BlockExit.Jump(new BlockEdge(2, [terms.Truncate(r.Load(terms.FieldAddress(second, alive), game.Boolean), 1)]));
					}),
					Block(terms, 2, [result], [first], r => BlockExit.Return(terms.ZeroExtend(result, 8))),
				];
			},
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, alive.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Brtrue_S, 8),
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, alive.Definition), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Boolean],
			terms => [new CutPoint(0, 0, []), new CutPoint(1, 5, []), new CutPoint(2, 8, [new LocalBinding(0, terms.ZeroExtend(terms.Symbol(2, 0, 1, game.Boolean), 8))])]);
	}

	/// <summary>
	/// <c>static void Clear(bool all) { if (all) { Registry.size = 0; } }</c>, where the metadata guard and the class initialization are
	/// behind the branch.
	/// </summary>
	public static BranchingMethod Clear(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Clear");
		ManagedField size = game.FindField("Registry", "size");
		return Create(method,
			(c, binary) =>
			{
				ulong slot = binary.GetSlot(game.Registry);
				Label end = c.CreateLabel();
				c.sub(rsp, 0x28);
				if (binary.Platform is NativePlatform.Windows)
				{
					c.test(cl, cl);
				}
				else
				{
					c.test(edi, edi);
				}
				c.je(end);
				LoadMetadata(c, binary, slot);
				InitializeClass(c, binary, slot);
				LoadGlobal(c, rax, slot);
				c.mov(rcx, __qword_ptr[rax + StaticFieldsOffset]);
				c.mov(__dword_ptr[rcx + SizeOffset], 0);
				c.Label(ref end);
				c.add(rsp, 0x28);
				c.ret();
			},
			terms =>
			[
				Block(terms, 0, [], [], r => BlockExit.Branch(terms.IsZero(terms.Argument(0, game.Boolean)), new BlockEdge(2, []), new BlockEdge(1, []))),
				Block(terms, 1, [], [], r =>
				{
					r.InitializeClass(0, game.Registry);
					r.Store(0, terms.FieldAddress(null, size), game.Int32, terms.Constant(0, 32));
					return BlockExit.Jump(new BlockEdge(2, []));
				}),
				Block(terms, 2, [], [], r => BlockExit.Return(null)),
			],
			[
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 4),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stsfld, size.Definition),
				new(CilOpCodes.Ret),
			],
			[],
			terms => [new CutPoint(0, 0, []), new CutPoint(1, 2, []), new CutPoint(2, 4, [])]);
	}

	/// <summary>
	/// <c>static int Sum(int count) { int s = 0; for (int i = 0; i &lt; count; i++) { s += i; } return s; }</c>, with the condition of the
	/// loop at its end.
	/// </summary>
	/// <remarks>
	/// Nothing in the machine code says what the type of the numbers is.
	/// </remarks>
	public static BranchingMethod Sum(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Sum");
		return Create(method,
			(c, binary) =>
			{
				Label end = c.CreateLabel();
				Label repeat = c.CreateLabel();
				c.xor(eax, eax);
				c.test(Argument32(binary, 0), Argument32(binary, 0));
				c.jle(end);
				c.xor(edx, edx);
				c.Label(ref repeat);
				c.add(eax, edx);
				c.inc(edx);
				c.cmp(edx, Argument32(binary, 0));
				c.jl(repeat);
				c.Label(ref end);
				c.ret();
			},
			terms =>
			{
				Term count = terms.Argument(0, game.Int32);
				Term zero = terms.Constant(0, 32);
				Term sum = terms.Symbol(2, 0, 32, null);
				Term index = terms.Symbol(2, 1, 32, null);
				Term result = terms.Symbol(3, 0, 32, null);
				Term next = terms.Add(index, terms.Constant(1, 32));
				return
				[
					Block(terms, 0, [], [], r => BlockExit.Branch(terms.Not(terms.Less(true, zero, count)), new BlockEdge(3, [zero]), new BlockEdge(1, []))),
					Block(terms, 1, [], [], r => BlockExit.Jump(new BlockEdge(2, [zero, zero]))),
					Block(terms, 2, [sum, index], [], r => BlockExit.Branch(terms.Less(true, next, count), new BlockEdge(2, [terms.Add(sum, index), next]), new BlockEdge(3, [terms.Add(sum, index)]))),
					Block(terms, 3, [result], [], r => BlockExit.Return(result)),
				];
			},
			[
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ble_S, 18),
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldloc_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Blt_S, 7),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Int32],
			terms =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 5, [new LocalBinding(0, terms.Constant(0, 32))]),
				new CutPoint(2, 7, [new LocalBinding(0, terms.Symbol(2, 0, 32, null)), new LocalBinding(1, terms.Symbol(2, 1, 32, null))]),
				new CutPoint(3, 18, [new LocalBinding(0, terms.Symbol(3, 0, 32, null))]),
			]);
	}

	/// <summary>
	/// <c>static int TotalHealth(Unit first) { int total = 0; while (first != null) { total += first.health; first = first.target; } return total; }</c>,
	/// where the reference in the loop is never null.
	/// </summary>
	public static BranchingMethod TotalHealth(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "TotalHealth");
		ManagedField health = game.FindField("Unit", "health");
		ManagedField target = game.FindField("Unit", "target");
		return Create(method,
			(c, binary) =>
			{
				Label end = c.CreateLabel();
				Label repeat = c.CreateLabel();
				c.xor(eax, eax);
				c.test(Argument64(binary, 0), Argument64(binary, 0));
				c.je(end);
				c.Label(ref repeat);
				c.add(eax, __dword_ptr[Argument64(binary, 0) + HealthOffset]);
				c.mov(Argument64(binary, 0), __qword_ptr[Argument64(binary, 0) + TargetOffset]);
				c.test(Argument64(binary, 0), Argument64(binary, 0));
				c.jne(repeat);
				c.Label(ref end);
				c.ret();
			},
			terms =>
			{
				Term first = terms.Argument(0, game.Unit);
				Term zero = terms.Constant(0, 32);
				Term total = terms.Symbol(1, 0, 32, game.Int32);
				Term unit = terms.Symbol(1, 1, 64, game.Unit);
				Term result = terms.Symbol(2, 0, 32, game.Int32);
				return
				[
					Block(terms, 0, [], [], r => BlockExit.Branch(terms.IsZero(first), new BlockEdge(2, [zero]), new BlockEdge(1, [zero, first]))),
					Block(terms, 1, [total, unit], [first, unit], r =>
					{
						Term sum = terms.Add(total, r.Load(terms.FieldAddress(unit, health), game.Int32));
						Term next = r.Load(terms.FieldAddress(unit, target), game.Unit);
						return BlockExit.Branch(terms.Not(terms.IsZero(next)), new BlockEdge(1, [sum, next]), new BlockEdge(2, [sum]));
					}),
					Block(terms, 2, [result], [], r => BlockExit.Return(result)),
				];
			},
			[
				new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Brfalse_S, 16),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Add), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldfld, target.Definition), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Brtrue_S, 6),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Unit],
			terms =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 6, [new LocalBinding(0, terms.Symbol(1, 0, 32, game.Int32)), new LocalBinding(1, terms.Symbol(1, 1, 64, game.Unit))]),
				new CutPoint(2, 16, [new LocalBinding(0, terms.Symbol(2, 0, 32, game.Int32))]),
			]);
	}

	/// <summary>
	/// <c>static int Repeat(Unit unit, int count) { int total = 0; do { total += unit.GetHealth(); count--; } while (count > 0); return total; }</c>,
	/// where the null check comes before the loop, because the object is the same in every round.
	/// </summary>
	public static BranchingMethod Repeat(SampleGame game)
	{
		ManagedMethod method = game.FindMethod("Battle", "Repeat");
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		return Create(method,
			(c, binary) =>
			{
				Label fail = c.CreateLabel();
				Label repeat = c.CreateLabel();
				c.push(rbx);
				c.push(rbp);
				c.push(r14);
				c.sub(rsp, 0x20);
				c.mov(r14, Argument64(binary, 0));
				c.mov(ebx, Argument32(binary, 1));
				c.xor(ebp, ebp);
				c.test(r14, r14);
				c.je(fail);
				c.Label(ref repeat);
				c.mov(Argument64(binary, 0), r14);
				c.xor(Argument32(binary, 1), Argument32(binary, 1));
				c.call(binary.GetAddress(getHealth)!.Value);
				c.add(ebp, eax);
				c.dec(ebx);
				c.test(ebx, ebx);
				c.jg(repeat);
				c.mov(eax, ebp);
				c.add(rsp, 0x20);
				c.pop(r14);
				c.pop(rbp);
				c.pop(rbx);
				c.ret();
				c.Label(ref fail);
				c.call(binary.GetHelper(HelperRole.ThrowNullReference));
				c.int3();
			},
			terms =>
			{
				Term unit = terms.Argument(0, game.Unit);
				Term zero = terms.Constant(0, 32);
				Term count = terms.Symbol(2, 0, 32, game.Int32);
				Term total = terms.Symbol(2, 1, 32, game.Int32);
				Term result = terms.Symbol(3, 0, 32, game.Int32);
				return
				[
					Block(terms, 0, [], [], r => BlockExit.Jump(new BlockEdge(1, []))),
					Block(terms, 1, [], [], r =>
					{
						r.CheckNotNull(0, unit);
						return BlockExit.Jump(new BlockEdge(2, [terms.Argument(1, game.Int32), zero]));
					}),
					Block(terms, 2, [count, total], [unit], r =>
					{
						Term sum = terms.Add(total, r.Call(0, getHealth, [unit], CalleeEvidence.SoleOwner)!);
						Term next = terms.Subtract(count, terms.Constant(1, 32));
						return BlockExit.Branch(terms.Less(true, zero, next), new BlockEdge(2, [next, sum]), new BlockEdge(3, [sum]));
					}),
					Block(terms, 3, [result], [unit], r => BlockExit.Return(result)),
				];
			},
			[
				new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stloc_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, getHealth.Definition), new(CilOpCodes.Add), new(CilOpCodes.Stloc_1),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Sub), new(CilOpCodes.Stloc_0),
				new(CilOpCodes.Ldloc_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Bgt_S, 4),
				new(CilOpCodes.Ldloc_1), new(CilOpCodes.Ret),
			],
			[game.Int32, game.Int32],
			terms =>
			[
				new CutPoint(0, 0, []),
				new CutPoint(1, 4, [new LocalBinding(0, terms.Argument(1, game.Int32)), new LocalBinding(1, terms.Constant(0, 32))]),
				new CutPoint(2, 4, [new LocalBinding(0, terms.Symbol(2, 0, 32, game.Int32)), new LocalBinding(1, terms.Symbol(2, 1, 32, game.Int32))]),
				new CutPoint(3, 16, [new LocalBinding(1, terms.Symbol(3, 0, 32, game.Int32))]),
			]);
	}

	private static BranchingMethod Create(ManagedMethod method, Action<Assembler, SampleBinary> assemble, Func<TermFactory, ImmutableArray<LiftedBlock>> lift,
		ImmutableArray<CilInstruction> code, ImmutableArray<ManagedType> locals, Func<TermFactory, ImmutableArray<CutPoint>> cutPoints)
	{
		return new BranchingMethod(new ProofSample(method, terms => new LiftedMethod(method, terms, [], lift(terms)), code, locals, cutPoints, []), assemble);
	}

	/// <summary>
	/// Creates a block.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="index">The number of the block.</param>
	/// <param name="parameters">What differs between the ways into the block.</param>
	/// <param name="nonNull">The references that are not null on every way into the block.</param>
	/// <param name="run">Records the effects of the block and returns how it ends.</param>
	private static LiftedBlock Block(TermFactory terms, int index, ImmutableArray<Term> parameters, ImmutableArray<Term> nonNull, Func<EffectRecorder, BlockExit> run)
	{
		EffectRecorder recorder = new(terms, index, nonNull, []);
		BlockExit exit = run(recorder);
		return new LiftedBlock(index, 0, parameters, [.. nonNull.OrderBy(t => t.Id)], [], [.. recorder.Effects], exit);
	}
}
