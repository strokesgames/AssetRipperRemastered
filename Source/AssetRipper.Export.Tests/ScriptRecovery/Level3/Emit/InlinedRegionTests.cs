using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Calls of methods with branches whose code is in several blocks of the caller.
/// </summary>
internal class InlinedRegionTests
{
	private const MethodAttributes PublicStatic = MethodAttributes.Public | MethodAttributes.Static;

	private readonly EmissionFixture fixture = new();
	private readonly ManagedType handle;
	private readonly ManagedField pointer;

	/// <summary>
	/// <c>public class Handle { private long pointer; }</c>, a small copy of <c>UnityEngine.Object</c>.
	/// </summary>
	public InlinedRegionTests()
	{
		TypeDefinition definition = fixture.AddType("Handle", Game.Scripts.CorLibTypeFactory.Object.Type);
		handle = Game.Model.GetManagedType(definition);
		pointer = fixture.AddField(definition, "pointer", Game.Int64, FieldAttributes.Private);
	}

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// <c>if (handle is alive) { Tick(); }</c>, where the two tests of the callee jump to the end of the caller.
	/// </summary>
	[Test]
	public async Task ACallDecidesABranch()
	{
		DefineIsAlive();
		string source = fixture.Print(CreateTick(fixture.AddMethod("Run", null, handle)));

		await Assert.That(source).IsEqualTo("if (Handle.IsAlive(P_0))\n{\nTick();\n}");
	}

	/// <summary>
	/// The operators of <c>UnityEngine.Object</c> all have the same code if one side is null. The comparison is taken that fits the branch.
	/// </summary>
	[Test]
	public async Task AComparisonIsPreferredToAConversion()
	{
		DefineIsAlive("op_Implicit");
		DefineOperator("op_Equality", true);
		DefineOperator("op_Inequality", false);
		string source = fixture.Print(CreateTick(fixture.AddMethod("Run", null, handle)));

		await Assert.That(source).IsEqualTo("if (P_0 != null)\n{\nTick();\n}");
	}

	/// <summary>
	/// The first handle is not null behind the start, and it is what the last blocks look at if the method comes from there. That must not
	/// let the call for the second handle go past the null check of the last blocks, because they need it for their own call.
	/// </summary>
	[Test]
	public async Task ACallEndsBeforeTheNextOne()
	{
		DefineIsAlive();
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, handle, handle, handle);
		TermFactory terms = new(EngineLimits.Default);
		Term first = terms.Argument(1, handle);
		Term second = terms.Argument(2, handle);
		Term last = terms.Symbol(5, 0, 64, handle);
		LiftedBlock start = Block(method, terms, 1, [], r => BlockExit.Branch(terms.IsZero(second), new BlockEdge(5, [first]), new BlockEdge(2, [])));
		LiftedMethod lifted = Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.IsZero(first), new BlockEdge(4, []), new BlockEdge(1, []))),
			new LiftedBlock(1, 1, [], [.. start.KnownNonNull, first], [], start.Effects, start.Exit),
			Block(method, terms, 2, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, second), 1), new BlockEdge(3, []), new BlockEdge(5, [first]))),
			Block(method, terms, 3, [], r => Tick(r, first)),
			Block(method, terms, 4, [], r => Tick(r, terms.Argument(3, handle))),
			Block(method, terms, 5, [last], r => BlockExit.Branch(terms.IsZero(last), new BlockEdge(7, []), new BlockEdge(6, [last]))),
			Block(method, terms, 6, [terms.Symbol(6, 0, 64, handle)], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, terms.Symbol(6, 0, 64, handle)), 1), new BlockEdge(8, []), new BlockEdge(7, []))),
			Block(method, terms, 7, [], r => BlockExit.Return(terms.Constant(3, 32))),
			Block(method, terms, 8, [], r => BlockExit.Return(terms.Constant(5, 32))));

		await Assert.That(fixture.Print(lifted)).Contains("Handle.IsAlive(P_1)");

		BlockExit Tick(EffectRecorder recorder, Term next)
		{
			recorder.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [terms.Argument(0, Game.Unit)]);
			return BlockExit.Jump(new BlockEdge(5, [next]));
		}
	}

	/// <summary>
	/// <c>handle.Choose(unit);</c>, whose code can all be written here, too: <c>if (unit.health == 1) { unit.Open(); } else { unit.Close(); }</c>.
	/// Only the check of the handle tells that there was a call.
	/// </summary>
	[Test]
	public async Task ANullCheckWithoutAnotherUseIsACall()
	{
		ManagedMethod open = fixture.AddMethod("Open", null);
		ManagedMethod close = fixture.AddMethod("Close", null);
		ManagedMethod run = fixture.AddMethod("Run", null, handle, Game.Unit);
		StubReason? reason = fixture.FindReason(CreateCaller(false));
		ManagedMethod choose = fixture.AddMethod(handle.Definition!, "Choose", MethodAttributes.Public, null, Game.Unit);
		fixture.Meanings[choose] = new CalleeMeaning(CreateChoice(choose, 1, false, false));

		using (Assert.Multiple())
		{
			await Assert.That(reason).IsEqualTo(StubReason.NullCheckWithoutSource);
			await Assert.That(fixture.Print(CreateCaller(false))).IsEqualTo("P_0.Choose(P_1);");
			await Assert.That(fixture.FindReason(CreateCaller(true))).IsEqualTo(StubReason.NullCheckWithoutSource).Because("the two calls are the other way round");
		}

		LiftedMethod CreateCaller(bool isOpposite)
		{
			return CreateChoice(run, 2, true, isOpposite);
		}

		LiftedMethod CreateChoice(ManagedMethod method, int parameter, bool isChecked, bool isOpposite)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term unit = terms.Argument(parameter, Game.Unit);
			ImmutableArray<Term> own = EntryFacts.GetNonNull(method, terms);
			EffectRecorder start = new(terms, 0, own, []);
			if (isChecked)
			{
				start.CheckNotNull(0, terms.Argument(1, handle));
			}
			start.CheckNotNull(0, unit);
			Term isOpen = terms.Equal(start.Load(terms.FieldAddress(unit, Game.FindField("Unit", "health")), Game.Int32), terms.Constant(1, 32));
			return Create(method, terms,
				new LiftedBlock(0, 0, [], own, [], [.. start.Effects], BlockExit.Branch(isOpen, new BlockEdge(1, []), new BlockEdge(2, []))),
				CreateCall(1, isOpposite ? close : open),
				CreateCall(2, isOpposite ? open : close));

			LiftedBlock CreateCall(int index, ManagedMethod callee)
			{
				ImmutableArray<Term> known = [.. own.Append(unit).OrderBy(t => t.Id)];
				EffectRecorder recorder = new(terms, index, known, []);
				recorder.Call(0, callee, [unit]);
				return new LiftedBlock(index, (ulong)index, [], known, [], [.. recorder.Effects], BlockExit.Return(null));
			}
		}
	}

	/// <summary>
	/// <c>return handle is alive;</c>, where both ways meet again and the result is a parameter of the last block.
	/// </summary>
	[Test]
	public async Task ACallGivesAValue()
	{
		DefineIsAlive();
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, handle);
		TermFactory terms = new(EngineLimits.Default);
		Term value = terms.Symbol(3, 0, 8, Game.Boolean);
		Term self = terms.Argument(1, handle);
		LiftedMethod lifted = Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(self, terms.Constant(0, 64)), new BlockEdge(2, []), new BlockEdge(1, []))),
			Block(method, terms, 1, [], r => BlockExit.Jump(new BlockEdge(3, [IsPointerSet(terms, r, self)]))),
			Block(method, terms, 2, [], r => BlockExit.Jump(new BlockEdge(3, [terms.Constant(0, 8)]))),
			Block(method, terms, 3, [value], r => BlockExit.Return(terms.Add(terms.ZeroExtend(value, 32), terms.Constant(2, 32)))));

		await Assert.That(fixture.Print(lifted)).IsEqualTo("return (Handle.IsAlive(P_0) ? 1 : 0) + 2;");
	}

	/// <summary>
	/// <c>private static int count; public static int GetCount() { if (count == 0) { count = 5; } return count; }</c>
	/// </summary>
	[Test]
	public async Task ACalleeWithEffectsIsReplaced()
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedMethod getCount = fixture.AddMethod(handle.Definition!, "GetCount", PublicStatic, Game.Int32);
		fixture.Meanings[getCount] = new CalleeMeaning(CreateCounter(getCount, count, 0));

		await Assert.That(fixture.Print(CreateCounter(fixture.AddMethod("Run", Game.Int32), count, 1))).IsEqualTo("return Handle.GetCount() + 1;");
	}

	/// <summary>
	/// Another method does the same and returns something else. A call of it would leave the use of the hidden field behind it as it is.
	/// </summary>
	[Test]
	public async Task TheCallWhoseValueIsUsedIsPreferred()
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		foreach ((string name, int added) in ((string, int)[])[("GetLast", 3), ("GetCount", 0), ("GetOther", 7)])
		{
			ManagedMethod getter = fixture.AddMethod(handle.Definition!, name, PublicStatic, Game.Int32);
			fixture.Meanings[getter] = new CalleeMeaning(CreateCounter(getter, count, added));
		}

		await Assert.That(fixture.Print(CreateCounter(fixture.AddMethod("Run", Game.Int32), count, 1))).IsEqualTo("return Handle.GetCount() + 1;");
	}

	/// <summary>
	/// <c>private static int count; public static void Grow() { if (count == 0) { count = 5; return; } count = 6; }</c> at the end of a method,
	/// where both ways have a return of their own.
	/// </summary>
	[Test]
	public async Task EveryWayCanHaveItsOwnReturn()
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedMethod grow = fixture.AddMethod(handle.Definition!, "Grow", PublicStatic, null);
		fixture.Meanings[grow] = new CalleeMeaning(CreateGrowth(grow, count, null, null));
		ManagedMethod nothing = fixture.AddMethod("Run", null);
		ManagedMethod value = fixture.AddMethod("RunAndCount", Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Print(CreateGrowth(nothing, count, null, null))).IsEqualTo("Handle.Grow();");
			await Assert.That(fixture.Print(CreateGrowth(value, count, 3, 3))).IsEqualTo("Handle.Grow();\nreturn 3;");
			await Assert.That(fixture.FindReason(CreateGrowth(value, count, 3, 4))).IsNotNull().Because("the caller goes on in another way");
		}
	}

	/// <summary>
	/// Nothing comes behind the call, so the compiler has copied the return to the end of each way, as for <c>list.Add(x);</c>.
	/// </summary>
	/// <param name="isStored">Whether the callee writes the field, or only reads it.</param>
	/// <param name="value">What the caller returns, or null if that is what the callee returns.</param>
	/// <param name="other">What it returns on the other way instead, or null.</param>
	/// <param name="expected">The source, or null if there is none.</param>
	[Test]
	[Arguments(true, null, null, "return Handle.Reset();")]
	[Arguments(false, null, null, "return Handle.Reset();")]
	[Arguments(true, 7, null, "Handle.Reset();\nreturn 7;")]
	[Arguments(true, 7, 8, null)]
	[Arguments(true, null, 3, null)]
	public async Task EachWayCanReturnOnItsOwn(bool isStored, int? value, int? other, string? expected)
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedMethod reset = fixture.AddMethod(handle.Definition!, "Reset", PublicStatic, Game.Int32);
		fixture.Meanings[reset] = new CalleeMeaning(CreateReset(reset, 1, 2));
		LiftedMethod caller = CreateReset(fixture.AddMethod("Run", Game.Int32), value ?? 1, other ?? value ?? 2);

		if (expected is null)
		{
			await Assert.That(fixture.FindReason(caller)).IsEqualTo(StubReason.InaccessibleMember);
		}
		else
		{
			await Assert.That(fixture.Print(caller)).IsEqualTo(expected);
		}

		// if (count == 0) { return first; } count = 0; return second;
		LiftedMethod CreateReset(ManagedMethod method, int first, int second)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term address = terms.FieldAddress(null, count);
			return Create(method, terms,
				Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(r.Load(address, Game.Int32), terms.Constant(0, 32)), new BlockEdge(1, []), new BlockEdge(2, []))),
				Block(method, terms, 1, [], r => BlockExit.Return(terms.Constant((UInt128)first, 32))),
				Block(method, terms, 2, [], r =>
				{
					if (isStored)
					{
						r.Store(0, address, Game.Int32, terms.Constant(0, 32));
					}
					return BlockExit.Return(terms.Constant((UInt128)second, 32));
				}));
		}
	}

	/// <summary>
	/// <c>for (int i = 0; i != target.health; i++) { Handle.GetCount(); }</c>, where the check for the next round comes behind the code of the
	/// call. It must stay in its own block.
	/// </summary>
	[Test]
	public async Task ACheckForTheNextRoundStaysBehindTheCall()
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedMethod getCount = fixture.AddMethod(handle.Definition!, "GetCount", PublicStatic, Game.Int32);
		fixture.Meanings[getCount] = new CalleeMeaning(CreateCounter(getCount, count, 0));
		ManagedMethod method = fixture.AddMethod("Run", null);
		TermFactory terms = new(EngineLimits.Default);
		Term address = terms.FieldAddress(null, count);
		Term target = terms.FieldAddress(terms.Argument(0, Game.Unit), Game.FindField("Unit", "target"));
		Term round = terms.Symbol(2, 0, 32, Game.Int32);
		Term counter = terms.Symbol(3, 0, 32, Game.Int32);
		Term next = terms.Symbol(5, 0, 32, Game.Int32);
		Term last = terms.Symbol(4, 0, 32, Game.Int32);
		LiftedMethod lifted = Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Jump(new BlockEdge(1, []))),
			Block(method, terms, 1, [], r => CheckTarget(r, terms.Constant(0, 32))),
			new LiftedBlock(2, 2, [round], [.. EntryFacts.GetNonNull(method, terms).Append(ReadTarget(2)).OrderBy(t => t.Id)], [], [],
				BlockExit.Branch(terms.Equal(round, terms.Load(terms.Memory(2, 0), terms.FieldAddress(ReadTarget(2), Game.FindField("Unit", "health")), Game.Int32)), new BlockEdge(6, []), new BlockEdge(3, [round]))),
			Block(method, terms, 3, [counter], r => BlockExit.Branch(terms.Equal(r.Load(address, Game.Int32), terms.Constant(0, 32)), new BlockEdge(4, [counter]), new BlockEdge(5, [counter]))),
			Block(method, terms, 4, [last], r =>
			{
				r.Store(0, address, Game.Int32, terms.Constant(5, 32));
				return BlockExit.Jump(new BlockEdge(5, [last]));
			}),
			Block(method, terms, 5, [next], r => CheckTarget(r, terms.Add(next, terms.Constant(1, 32)))),
			Block(method, terms, 6, [], r => BlockExit.Return(null)));

		await Assert.That(fixture.Print(lifted)).IsEqualTo("for (int i = 0; i != target.health; i++)\n{\nHandle.GetCount();\n}");

		Term ReadTarget(int block)
		{
			return terms.Load(terms.Memory(block, 0), target, Game.Unit);
		}

		BlockExit CheckTarget(EffectRecorder recorder, Term value)
		{
			recorder.CheckNotNull(0, recorder.Load(target, Game.Unit));
			return BlockExit.Jump(new BlockEdge(2, [value]));
		}
	}

	/// <summary>
	/// <c>int Read() { if (pointer == 0) { return 0; } return amount; }</c> has only one test, but it explains the second field, too.
	/// </summary>
	[Test]
	public async Task AMethodThatExplainsMoreMembersIsPreferredToAGetter()
	{
		ManagedField amount = fixture.AddField(handle.Definition!, "amount", Game.Int32, FieldAttributes.Private);
		fixture.Define(handle, "GetPointer", MethodAttributes.Public, Game.Int64, [], (t, r) => r.Load(t.FieldAddress(t.Argument(0, handle), pointer), Game.Int64));
		ManagedMethod read = fixture.AddMethod(handle.Definition!, "Read", MethodAttributes.Public, Game.Int32);
		fixture.Meanings[read] = new CalleeMeaning(CreateRead(read, 0));
		string source = fixture.Print(CreateRead(fixture.AddMethod("Run", Game.Int32, handle), 1));

		await Assert.That(source).IsEqualTo("return P_0.Read();");

		LiftedMethod CreateRead(ManagedMethod method, int argument)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term self = terms.Argument(argument, handle);
			return Create(method, terms,
				Block(method, terms, 0, [], r =>
				{
					r.CheckNotNull(0, self);
					return BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, self), 1), new BlockEdge(2, []), new BlockEdge(1, []));
				}),
				Block(method, terms, 1, [], r => BlockExit.Return(terms.Constant(0, 32))),
				Block(method, terms, 2, [], r =>
				{
					r.CheckNotNull(0, self);
					return BlockExit.Return(r.Load(terms.FieldAddress(self, amount), Game.Int32));
				}));
		}
	}

	/// <summary>
	/// <c>bool Equals(object other) { if (pointer == 0) { return other == null; } return other != null; }</c> is the same as <c>GetPointer() == 0</c> if
	/// the other object is null, but nobody would write that.
	/// </summary>
	[Test]
	public async Task AGetterIsPreferredToAMethodWithoutAReasonForItsArgument()
	{
		fixture.Define(handle, "GetPointer", MethodAttributes.Public, Game.Int64, [], (t, r) => r.Load(t.FieldAddress(t.Argument(0, handle), pointer), Game.Int64));
		ManagedMethod equals = fixture.AddMethod(handle.Definition!, "IsSame", MethodAttributes.Public, Game.Boolean, Game.Model.ObjectType);
		TermFactory terms = new(EngineLimits.Default);
		Term other = terms.ZeroExtend(terms.Equal(terms.Argument(1, Game.Model.ObjectType), terms.Constant(0, 64)), 8);
		Term notOther = terms.ZeroExtend(terms.Not(terms.Equal(terms.Argument(1, Game.Model.ObjectType), terms.Constant(0, 64))), 8);
		fixture.Meanings[equals] = new CalleeMeaning(Create(equals, terms,
			Block(equals, terms, 0, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, terms.Argument(0, handle)), 1), new BlockEdge(2, []), new BlockEdge(1, []))),
			Block(equals, terms, 1, [], r => BlockExit.Return(other)),
			Block(equals, terms, 2, [], r => BlockExit.Return(notOther))));
		ManagedMethod method = fixture.AddMethod("Run", Game.Int32, handle);
		TermFactory own = new(EngineLimits.Default);
		string source = fixture.Print(Create(method, own,
			Block(method, own, 0, [], r =>
			{
				r.CheckNotNull(0, own.Argument(1, handle));
				return BlockExit.Branch(own.Truncate(IsPointerSet(own, r, own.Argument(1, handle)), 1), new BlockEdge(2, []), new BlockEdge(1, []));
			}),
			Block(method, own, 1, [], r => BlockExit.Return(own.Constant(3, 32))),
			Block(method, own, 2, [], r => BlockExit.Return(own.Constant(4, 32)))));

		await Assert.That(source).Contains("P_0.GetPointer()").And.DoesNotContain("IsSame");
	}

	/// <summary>
	/// <c>IsAlive</c> says more than a getter for the pointer.
	/// </summary>
	[Test]
	public async Task AMethodWithBranchesIsPreferredToAGetter()
	{
		DefineIsAlive();
		ManagedMethod getter = fixture.Define(handle, "GetPointer", MethodAttributes.Public, Game.Int64, [], (t, r) => r.Load(t.FieldAddress(t.Argument(0, handle), pointer), Game.Int64));
		string source = fixture.Print(CreateTick(fixture.AddMethod("Run", null, handle)));

		await Assert.That(source).IsEqualTo("if (Handle.IsAlive(P_0))\n{\nTick();\n}").Because($"{getter} is only a part of it");
	}

	/// <summary>
	/// The caller does something else on one of the ways, so there is no such call.
	/// </summary>
	[Test]
	public async Task OtherCodeIsNoCall()
	{
		DefineIsAlive();
		ManagedMethod method = fixture.AddMethod("Run", null, handle);
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(1, handle);
		LiftedMethod lifted = Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(self, terms.Constant(0, 64)), new BlockEdge(2, []), new BlockEdge(1, []))),
			Block(method, terms, 1, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, self), 1), new BlockEdge(2, []), new BlockEdge(3, []))),
			Block(method, terms, 2, [], r =>
			{
				r.Call(0, Game.FindMethod("Unit", "Tick"), [terms.Argument(0, Game.Unit)]);
				return BlockExit.Return(null);
			}),
			Block(method, terms, 3, [], r => BlockExit.Return(null)));

		await Assert.That(fixture.FindReason(lifted)).IsEqualTo(StubReason.InaccessibleMember).Because("null and a handle that is alive go the same way");
	}

	/// <summary>
	/// The checker walks through both methods on every path.
	/// </summary>
	[Test]
	public async Task AWrongCallIsRefused()
	{
		MethodDefinition isAlive = DefineIsAlive().Definition;
		MethodDefinition isEqual = DefineOperator("op_Equality", true).Definition;
		MethodDefinition isNull = fixture.Define(handle, "IsNull", PublicStatic, Game.Boolean, [handle], (t, r) => t.ZeroExtend(t.Equal(t.Argument(0, handle), t.Constant(0, 64)), 8)).Definition;
		MethodDefinition tick = Game.FindMethod("Unit", "Tick").Definition;
		LiftedMethod method = CreateTick(fixture.AddMethod("Run", null, handle));

		using (Assert.Multiple())
		{
			await Assert.That(Check([1], CilOpCodes.Brfalse, Argument(), new(CilOpCodes.Call, isAlive))).IsEqualTo("None");
			await Assert.That(Check([2], CilOpCodes.Brtrue, Argument(), new(CilOpCodes.Ldnull), new(CilOpCodes.Call, isEqual))).IsEqualTo("None");
			await Assert.That(Check([1], CilOpCodes.Brtrue, Argument(), new(CilOpCodes.Call, isAlive))).IsNotEqualTo("None").Because("the ways are exchanged");
			await Assert.That(Check([2], CilOpCodes.Brfalse, Argument(), new(CilOpCodes.Ldnull), new(CilOpCodes.Call, isEqual))).IsNotEqualTo("None").Because("it is the opposite");
			await Assert.That(Check([1], CilOpCodes.Brtrue, Argument(), new(CilOpCodes.Call, isNull))).IsNotEqualTo("None").Because("it does not look at the pointer");
			await Assert.That(Check([], CilOpCodes.Brfalse, Argument(), new(CilOpCodes.Call, isAlive))).IsNotEqualTo("None").Because("the machine code has no call");
			await Assert.That(Check([1], CilOpCodes.Brfalse, new(CilOpCodes.Ldnull), new(CilOpCodes.Call, isAlive))).IsNotEqualTo("None").Because("it is another handle");
			await Assert.That(Check([2], CilOpCodes.Brtrue, Argument(), Argument(), new(CilOpCodes.Call, isEqual))).IsNotEqualTo("None").Because("a handle is equal to itself");
		}

		static CilInstruction Argument()
		{
			return new CilInstruction(CilOpCodes.Ldarg_1);
		}

		// <c>if (condition) { Tick(); }</c>
		string Check(int[] inlined, CilOpCode branch, params CilInstruction[] condition)
		{
			CilMethodBody body = new();
			CilInstructionLabel end = new();
			body.Instructions.AddRange(condition);
			body.Instructions.Add(branch, end);
			body.Instructions.Add(CilOpCodes.Ldarg_0);
			body.Instructions.Add(CilOpCodes.Callvirt, tick);
			end.Instruction = body.Instructions.Add(CilOpCodes.Ret);
			int count = condition.Length;
			try
			{
				return fixture.Check(method, new GeneratedBody(body, new Witness([new CutPoint(0, 0, []), new CutPoint(2, count + 1, []), new CutPoint(3, count + 3, [])], [], [], [.. inlined]))).Obligation.ToString();
			}
			catch (StubException exception)
			{
				return exception.Reason.ToString();
			}
		}
	}

	/// <summary>
	/// <c>public static bool IsAlive(Handle handle) { return handle != null &amp;&amp; handle.pointer != 0; }</c>
	/// </summary>
	private ManagedMethod DefineIsAlive(string name = "IsAlive")
	{
		ManagedMethod method = AddOperator(name, handle);
		TermFactory terms = new(EngineLimits.Default);
		Term argument = terms.Argument(0, handle);
		fixture.Meanings[method] = new CalleeMeaning(Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(argument, terms.Constant(0, 64)), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(method, terms, 1, [], r => BlockExit.Return(terms.Constant(0, 8))),
			Block(method, terms, 2, [], r => BlockExit.Return(IsPointerSet(terms, r, argument)))));
		return method;
	}

	/// <summary>
	/// Compares two handles. One without a pointer is equal to null.
	/// </summary>
	private ManagedMethod DefineOperator(string name, bool isEquality)
	{
		ManagedMethod method = AddOperator(name, handle, handle);
		TermFactory terms = new(EngineLimits.Default);
		Term a = terms.Argument(0, handle);
		Term b = terms.Argument(1, handle);
		Term yes = terms.Constant(isEquality ? 1u : 0u, 8);
		Term no = terms.Constant(isEquality ? 0u : 1u, 8);
		fixture.Meanings[method] = new CalleeMeaning(Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(b, terms.Constant(0, 64)), new BlockEdge(1, []), new BlockEdge(4, []))),
			Block(method, terms, 1, [], r => BlockExit.Branch(terms.Equal(a, terms.Constant(0, 64)), new BlockEdge(2, []), new BlockEdge(3, []))),
			Block(method, terms, 2, [], r => BlockExit.Return(yes)),
			Block(method, terms, 3, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, a), 1), new BlockEdge(5, []), new BlockEdge(2, []))),
			Block(method, terms, 4, [], r => BlockExit.Branch(terms.Equal(a, b), new BlockEdge(2, []), new BlockEdge(5, []))),
			Block(method, terms, 5, [], r => BlockExit.Return(no))));
		return method;
	}

	private ManagedMethod AddOperator(string name, params ManagedType[] parameters)
	{
		MethodAttributes special = name.StartsWith("op_", StringComparison.Ordinal) ? MethodAttributes.SpecialName : 0;
		return fixture.AddMethod(handle.Definition!, name, PublicStatic | special, Game.Boolean, parameters);
	}

	/// <summary>
	/// <c>if (index &lt; count) { return first; } Fail();</c>, where the compiler knew that <c>Fail</c> only throws. The code of
	/// <c>List&lt;T&gt;.get_Item</c> looks like this.
	/// </summary>
	/// <param name="isOther">Whether the caller calls another method there.</param>
	/// <param name="isTrap">Whether nothing comes behind the call in the caller, or it returns.</param>
	/// <param name="expected">The source, or null if there is none.</param>
	[Test]
	[Arguments(false, true, "return Handle.Get(P_0) + 1;")]
	[Arguments(true, true, null)]
	[Arguments(false, false, null)]
	public async Task ACalleeCanCallAMethodThatNeverReturns(bool isOther, bool isTrap, string? expected)
	{
		ManagedField count = fixture.AddField(handle.Definition!, "count", Game.Int32, FieldAttributes.Private | FieldAttributes.Static);
		ManagedMethod fail = fixture.AddMethod(handle.Definition!, "Fail", MethodAttributes.Private | MethodAttributes.Static, null);
		ManagedMethod other = fixture.AddMethod(handle.Definition!, "FailAgain", MethodAttributes.Private | MethodAttributes.Static, null);
		ManagedMethod get = fixture.AddMethod(handle.Definition!, "Get", PublicStatic, Game.Int32, Game.Int32);
		fixture.Meanings[get] = new CalleeMeaning(CreateChecked(get, 0, fail, true, 0));
		LiftedMethod caller = CreateChecked(fixture.AddMethod("Run", Game.Int32, Game.Int32), 1, isOther ? other : fail, isTrap, 1);

		if (expected is null)
		{
			await Assert.That(fixture.FindReason(caller)).IsNotNull();
		}
		else
		{
			await Assert.That(fixture.Print(caller)).IsEqualTo(expected);
		}

		LiftedMethod CreateChecked(ManagedMethod method, int argument, ManagedMethod called, bool isEnd, int added)
		{
			TermFactory terms = new(EngineLimits.Default);
			Term address = terms.FieldAddress(null, count);
			return Create(method, terms,
				Block(method, terms, 0, [], r => BlockExit.Branch(terms.Less(true, terms.Argument(argument, Game.Int32), r.Load(address, Game.Int32)), new BlockEdge(1, []), new BlockEdge(2, []))),
				Block(method, terms, 1, [], r => BlockExit.Return(terms.Add(r.Load(address, Game.Int32), terms.Constant((UInt128)added, 32)))),
				Block(method, terms, 2, [], r =>
				{
					r.Call(0, called, [], CalleeEvidence.SoleOwner);
					return isEnd ? BlockExit.Throw(terms.NeverReturned(called)) : BlockExit.Return(terms.Constant(0, 32));
				}));
		}
	}

	/// <summary>
	/// <c>if (Handle.AreSame(b, a)) { return 2; } return 5;</c> with the code of <c>UnityEngine.Object.CompareBaseObjects</c>. It begins
	/// with <c>a == null &amp;&amp; b == null</c>, whose halves have no order.
	/// </summary>
	/// <param name="isInOrder">Whether the caller has the half for the first argument first.</param>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task TwoNullTestsDoNotSayWhichArgumentIsWhich(bool isInOrder)
	{
		ManagedMethod areSame = fixture.AddMethod(handle.Definition!, "AreSame", PublicStatic, Game.Boolean, handle, handle);
		fixture.Meanings[areSame] = new CalleeMeaning(CreateComparison(areSame, 0, 1, true, false));
		LiftedMethod caller = CreateComparison(fixture.AddMethod("Run", Game.Int32, handle, handle), 2, 1, isInOrder, true);

		await Assert.That(fixture.Print(caller)).IsEqualTo("if (Handle.AreSame(P_1, P_0))\n{\nreturn 2;\n}\nreturn 5;");
	}

	/// <param name="method">The method that has the code.</param>
	/// <param name="first">The number of the argument that is compared first.</param>
	/// <param name="second">The number of the other one.</param>
	/// <param name="isInOrder">Whether the test of the first one is made first.</param>
	/// <param name="isUsed">Whether the ways meet and choose a number, or each one returns the answer.</param>
	private LiftedMethod CreateComparison(ManagedMethod method, int first, int second, bool isInOrder, bool isUsed)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term none = terms.Constant(0, 64);
		foreach (int argument in isInOrder ? [first, second] : (int[])[second, first])
		{
			terms.Equal(terms.Argument(argument, handle), none);
		}
		Term a = terms.Argument(first, handle);
		Term b = terms.Argument(second, handle);
		Term answer = terms.Symbol(7, 0, 1, Game.Boolean);
		LiftedBlock[] rest = !isUsed ? [] :
		[
			Block(method, terms, 7, [answer], r => BlockExit.Branch(answer, new BlockEdge(8, []), new BlockEdge(9, []))),
			Block(method, terms, 8, [], r => BlockExit.Return(terms.Constant(2, 32))),
			Block(method, terms, 9, [], r => BlockExit.Return(terms.Constant(5, 32))),
		];
		return Create(method, terms,
		[
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.And(terms.Equal(a, none), terms.Equal(b, none)), new BlockEdge(6, []), new BlockEdge(1, []))),
			Block(method, terms, 1, [], r => BlockExit.Branch(terms.Equal(b, none), new BlockEdge(5, []), new BlockEdge(2, []))),
			Block(method, terms, 2, [], r => BlockExit.Branch(terms.Equal(a, none), new BlockEdge(4, []), new BlockEdge(3, []))),
			Block(method, terms, 3, [], r => End(terms.Equal(a, b))),
			Block(method, terms, 4, [], r => End(IsUnset(r, b))),
			Block(method, terms, 5, [], r => End(IsUnset(r, a))),
			Block(method, terms, 6, [], r => End(terms.True)),
			.. rest,
		]);

		BlockExit End(Term condition)
		{
			return isUsed ? BlockExit.Jump(new BlockEdge(7, [condition])) : BlockExit.Return(terms.ZeroExtend(condition, 8));
		}

		Term IsUnset(EffectRecorder recorder, Term reference)
		{
			recorder.CheckNotNull(0, reference);
			return terms.Equal(recorder.Load(terms.FieldAddress(reference, pointer), Game.Int64), none);
		}
	}

	/// <summary>
	/// No source code says that a call never returns, so nothing is written for a trap that belongs to no known method.
	/// </summary>
	[Test]
	public async Task ATrapHasNoSource()
	{
		ManagedMethod fail = fixture.AddMethod(handle.Definition!, "Fail", PublicStatic, null);
		ManagedMethod method = fixture.AddMethod("Run", null);
		TermFactory terms = new(EngineLimits.Default);
		LiftedMethod lifted = Create(method, terms, Block(method, terms, 0, [], r =>
		{
			r.Call(0, fail, [], CalleeEvidence.SoleOwner);
			return BlockExit.Throw(terms.NeverReturned(fail));
		}));

		await Assert.That(fixture.FindReason(lifted)).IsEqualTo(StubReason.ControlFlow);
	}

	/// <summary>
	/// <c>Find(out Handle found); if (found is alive) { found.Open(); }</c>, where every block reads the variable again and the last one checks it
	/// again, although the call has shown already that it is not null.
	/// </summary>
	[Test]
	public async Task AVariableIsCheckedAgainBehindTheCall()
	{
		DefineIsAlive();
		ManagedMethod find = fixture.AddMethod("Find", null, Game.Model.GetByReferenceType(handle));
		find.Definition.ParameterDefinitions.Add(new ParameterDefinition(1, "found", ParameterAttributes.Out));
		ManagedMethod open = fixture.AddMethod(handle.Definition!, "Open", MethodAttributes.Public, null);
		ManagedMethod method = fixture.AddMethod("Run", null);
		TermFactory terms = new(EngineLimits.Default);
		Term variable = terms.VariableAddress(0, handle);
		LiftedMethod lifted = Create(method, terms,
			Block(method, terms, 0, [], r =>
			{
				r.Call(0, find, [terms.Argument(0, Game.Unit), variable]);
				return BlockExit.Branch(terms.IsZero(r.Load(variable, handle)), new BlockEdge(3, []), new BlockEdge(1, []));
			}),
			Block(method, terms, 1, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, r.Load(variable, handle)), 1), new BlockEdge(2, []), new BlockEdge(3, []))),
			Block(method, terms, 2, [], r =>
			{
				Term found = r.Load(variable, handle);
				r.CheckNotNull(0, found);
				r.Call(0, open, [found]);
				return BlockExit.Jump(new BlockEdge(3, []));
			}),
			Block(method, terms, 3, [], r => BlockExit.Return(null)));
		lifted = new LiftedMethod(method, terms, [new FrameVariable(0, handle)], lifted.Blocks);

		await Assert.That(fixture.Print(lifted)).IsEqualTo("Find(out var found);\nif (Handle.IsAlive(found))\n{\nfound.Open();\n}");
	}

	private LiftedMethod CreateTick(ManagedMethod method)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term self = terms.Argument(1, handle);
		return Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(self, terms.Constant(0, 64)), new BlockEdge(3, []), new BlockEdge(1, []))),
			Block(method, terms, 1, [], r => BlockExit.Branch(terms.Truncate(IsPointerSet(terms, r, self), 1), new BlockEdge(2, []), new BlockEdge(3, []))),
			Block(method, terms, 2, [], r =>
			{
				r.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [terms.Argument(0, Game.Unit)]);
				return BlockExit.Jump(new BlockEdge(3, []));
			}),
			Block(method, terms, 3, [], r => BlockExit.Return(null)));
	}

	private LiftedMethod CreateCounter(ManagedMethod method, ManagedField count, int added)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term address = terms.FieldAddress(null, count);
		Term value = terms.Symbol(2, 0, 32, Game.Int32);
		Term? current = null;
		return Create(method, terms,
			Block(method, terms, 0, [], r =>
			{
				current = r.Load(address, Game.Int32);
				return BlockExit.Branch(terms.Equal(current, terms.Constant(0, 32)), new BlockEdge(1, []), new BlockEdge(2, [current]));
			}),
			Block(method, terms, 1, [], r =>
			{
				r.Store(0, address, Game.Int32, terms.Constant(5, 32));
				return BlockExit.Jump(new BlockEdge(2, [terms.Constant(5, 32)]));
			}),
			Block(method, terms, 2, [value], r => BlockExit.Return(terms.Add(value, terms.Constant((UInt128)added, 32)))));
	}

	private LiftedMethod CreateGrowth(ManagedMethod method, ManagedField count, int? first, int? second)
	{
		TermFactory terms = new(EngineLimits.Default);
		Term address = terms.FieldAddress(null, count);
		return Create(method, terms,
			Block(method, terms, 0, [], r => BlockExit.Branch(terms.Equal(r.Load(address, Game.Int32), terms.Constant(0, 32)), new BlockEdge(1, []), new BlockEdge(2, []))),
			Block(method, terms, 1, [], r => End(r, 5, first)),
			Block(method, terms, 2, [], r => End(r, 6, second)));

		BlockExit End(EffectRecorder recorder, uint stored, int? value)
		{
			recorder.Store(0, address, Game.Int32, terms.Constant(stored, 32));
			return BlockExit.Return(value is { } number ? terms.Constant((UInt128)number, 32) : null);
		}
	}

	private Term IsPointerSet(TermFactory terms, EffectRecorder recorder, Term reference)
	{
		return terms.ZeroExtend(terms.Not(terms.Equal(recorder.Load(terms.FieldAddress(reference, pointer), Game.Int64), terms.Constant(0, 64))), 8);
	}

	private static LiftedMethod Create(ManagedMethod method, TermFactory terms, params LiftedBlock[] blocks)
	{
		return new LiftedMethod(method, terms, [], [.. blocks]);
	}

	private static LiftedBlock Block(ManagedMethod method, TermFactory terms, int index, ImmutableArray<Term> parameters, Func<EffectRecorder, BlockExit> lift)
	{
		ImmutableArray<Term> nonNull = EntryFacts.GetNonNull(method, terms);
		EffectRecorder recorder = new(terms, index, nonNull, []);
		BlockExit exit = lift(recorder);
		return new LiftedBlock(index, (ulong)index, parameters, nonNull, [], [.. recorder.Effects], exit);
	}
}
