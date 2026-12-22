using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The reasons the planner gives for methods without a counterpart in C#. Those for constructors are in <see cref="ConstructorTests"/>.
/// </summary>
internal class StubReasonTests
{
	private readonly EmissionFixture fixture = new();
	private readonly ManagedMethod method;

	private SampleGame Game => fixture.Game;

	public StubReasonTests()
	{
		method = fixture.AddMethod("Run", null, Game.Unit);
	}

	[Test]
	public async Task EffectsThatAreNotEnabled()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(Find((t, r) => r.VirtualCall(0, Game.FindMethod("Unit", "Tick"), [Self(t)]))).IsEqualTo(StubReason.VirtualCall);
			await Assert.That(Find((t, r) => Ignore(r.AllocateArray(0, numbers, t.Constant(1, 32))))).IsEqualTo(StubReason.ArrayAccess);
			await Assert.That(Find((t, r) => Ignore(r.Box(0, Game.Int32, t.Constant(1, 32), Game.Model.ObjectType)))).IsEqualTo(StubReason.Boxing);
			await Assert.That(Find((t, r) => Run(() => r.MemoryBarrier(0)))).IsEqualTo(StubReason.MemoryBarrier);
			await Assert.That(Find((t, r) => Run(() => r.ThrowIf(0, t.IsZero(Other(t)), RuntimeException.IndexOutOfRange)))).IsEqualTo(StubReason.ArrayAccess);
			await Assert.That(Find((t, r) => Run(() => r.ThrowIf(0, t.IsZero(Other(t)), RuntimeException.InvalidCast)))).IsEqualTo(StubReason.TypeTest);
			await Assert.That(Find((t, r) => Run(() => r.ThrowIf(0, t.IsZero(Other(t)), RuntimeException.DivideByZero)))).IsEqualTo(StubReason.NotExpressible);
		}
	}

	[Test]
	public async Task BlocksThatAreNotEnabled()
	{
		TermFactory terms = new(EngineLimits.Default);
		Term condition = terms.IsZero(terms.Argument(1, Game.Unit));
		LiftedBlock end = CreateBlock(1, BlockExit.Return(null));

		using (Assert.Multiple())
		{
			await Assert.That(Find(terms, CreateBlock(0, BlockExit.Branch(condition, new BlockEdge(1, []), new BlockEdge(2, []))), end, CreateBlock(2, BlockExit.Return(null)))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(Find(terms, CreateBlock(0, BlockExit.Jump(new BlockEdge(1, []))), CreateBlock(1, BlockExit.Branch(condition, new BlockEdge(1, []), new BlockEdge(2, []))), CreateBlock(2, BlockExit.Return(null)))).IsEqualTo(StubReason.Loop);
			await Assert.That(Find(terms, CreateBlock(0, BlockExit.Throw(terms.Argument(1, Game.Unit))))).IsEqualTo(StubReason.Throw);
			await Assert.That(fixture.FindReason(new LiftedMethod(method, terms, [new FrameVariable(0, Game.Int32)], [CreateBlock(0, BlockExit.Return(null))]))).IsEqualTo(StubReason.ByReference);
		}
	}

	[Test]
	public async Task ValuesThatAreNotEnabled()
	{
		ManagedType numbers = Game.Model.GetArrayType(Game.Int32);
		ManagedType reference = Game.Model.GetByReferenceType(Game.Int32);
		ManagedMethod clear = fixture.AddMethod(Game.FindType("Box`1").Definition!, "Clear", MethodAttributes.Public, null);
		ManagedMethod useAll = fixture.AddMethod("Use", null, Game.Point);
		ManagedMethod useReference = Game.FindMethod("Unit", "AddTo");

		using (Assert.Multiple())
		{
			await Assert.That(Find(Game.Int32, [numbers], (t, r) => t.ArrayLength(t.Argument(1, numbers)))).IsEqualTo(StubReason.ArrayAccess);
			await Assert.That(Find(Game.Int32, [numbers], (t, r) => r.Load(t.ElementAddress(t.Argument(1, numbers), t.Constant(0, 32), Game.Int32), Game.Int32))).IsEqualTo(StubReason.ArrayAccess);
			await Assert.That(Find(Game.Boolean, [Game.Unit], (t, r) => t.ZeroExtend(t.IsInstance(Other(t), Game.Unit), 8))).IsEqualTo(StubReason.TypeTest);
			await Assert.That(Find(Game.Int32, [Game.Int32], (t, r) => t.IfThenElse(t.IsZero(t.Argument(1, Game.Int32)), t.Constant(5, 32), t.Argument(1, Game.Int32)))).IsEqualTo(StubReason.ControlFlow);
			await Assert.That(Find(Game.Int32, [reference], (t, r) => r.Load(t.Argument(1, reference), Game.Int32))).IsEqualTo(StubReason.ByReference);
			await Assert.That(Find((t, r) => r.Call(0, useReference, [Self(t), t.FieldAddress(Self(t), Game.FindField("Unit", "health"))]))).IsEqualTo(StubReason.ByReference);
			await Assert.That(Find(null, [Game.Point], (t, r) => r.Call(0, useAll, [Self(t), t.Argument(1, Game.Point)]))).IsEqualTo(StubReason.StructValue);
			await Assert.That(Find(Game.Model.GetManagedType(Game.Int32.Signature.MakePointerType()), [], (t, r) => t.Constant(0, 64))).IsEqualTo(StubReason.UnsafeCode);
			await Assert.That(Find(Game.Model.ObjectType, [], (t, r) => t.TypeHandle(Game.Unit))).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(Find((t, r) => r.Call(0, clear, [Other(t)]))).IsEqualTo(StubReason.GenericCode);
		}
	}

	[Test]
	public async Task ChecksWithoutAnInstruction()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find((t, r) => Run(() => r.CheckNotNull(0, Other(t))))).IsEqualTo(StubReason.NullCheckWithoutSource);
			await Assert.That(Find((t, r) => Run(() => r.InitializeClass(0, Game.Registry)))).IsEqualTo(StubReason.ClassInitializationWithoutSource);
			await Assert.That(Find((t, r) =>
			{
				r.CheckNotNull(0, Other(t));
				return r.Call(0, Game.FindMethod("Unit", "Enlist"), [Self(t)]);
			})).IsEqualTo(StubReason.NullCheckWithoutSource).Because("the call uses another object");
			await Assert.That(Find((t, r) => r.Call(0, Game.FindMethod("Unit", "Enlist"), [Other(t)]))).IsEqualTo(StubReason.NotExpressible).Because("the instruction would check the object and the machine code does not");
			await Assert.That(Find((t, r) => Ignore(r.Allocate(0, Game.Unit)))).IsEqualTo(StubReason.NotExpressible).Because("an object without a constructor call");
		}
	}

	[Test]
	public async Task MembersThatTheSourceCannotName()
	{
		TypeDefinition entity = Game.FindType("Entity").Definition!;
		ManagedField secret = fixture.AddField(entity, "secret", Game.Int32, FieldAttributes.Private);
		ManagedField backing = fixture.AddField(Game.Unit.Definition!, "<Rank>k__BackingField", Game.Int32, FieldAttributes.Private);
		ManagedField constant = fixture.AddField(Game.Unit.Definition!, "limit", Game.Int32, FieldAttributes.Public | FieldAttributes.InitOnly);
		ManagedMethod hidden = fixture.AddMethod(entity, "Hide", MethodAttributes.Private, null);
		ManagedMethod lambda = fixture.AddMethod("<Run>b__0", null);

		using (Assert.Multiple())
		{
			await Assert.That(Find(Game.Int32, [], (t, r) => r.Load(t.FieldAddress(Self(t), secret), Game.Int32))).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(Find((t, r) => r.Call(0, hidden, [Self(t)]))).IsEqualTo(StubReason.InaccessibleMember);
			await Assert.That(Find(Game.Int32, [], (t, r) => r.Load(t.FieldAddress(Self(t), backing), Game.Int32))).IsEqualTo(StubReason.CompilerGeneratedMember);
			await Assert.That(Find((t, r) => r.Call(0, lambda, [Self(t)]))).IsEqualTo(StubReason.CompilerGeneratedMember);
			await Assert.That(Find(Game.Int32, [], (t, r) => r.Load(t.FieldAddress(Self(t), constant), Game.Int32))).IsNull();
			await Assert.That(Find((t, r) => Run(() => r.Store(0, t.FieldAddress(Self(t), constant), Game.Int32, t.Constant(1, 32))))).IsEqualTo(StubReason.InaccessibleMember).Because("only a constructor can assign to a read-only field");
		}
	}

	[Test]
	public async Task ALocalNeedsATypeThatTheSourceCanName()
	{
		TypeDefinition hidden = fixture.AddType("Hidden", Game.Model.ObjectType.Definition!, TypeAttributes.NestedPrivate, Game.FindType("Entity").Definition);
		ManagedMethod create = fixture.AddMethod(Game.FindType("Entity").Definition!, "Create", MethodAttributes.Public | MethodAttributes.Static, Game.Model.GetManagedType(hidden));
		ManagedMethod use = fixture.AddMethod("Use", null, Game.Model.ObjectType);

		await Assert.That(Find((t, r) =>
		{
			Term created = r.Call(0, create, [])!;
			r.Call(0, use, [Self(t), created]);
			return r.Call(0, use, [Self(t), created]);
		})).IsEqualTo(StubReason.InaccessibleMember);
	}

	[Test]
	public async Task VirtualMethodsAreOnlyCalledDirectlyOnTheBase()
	{
		TypeDefinition elite = fixture.AddType("Elite", Game.Unit.Definition!);
		TypeDefinition boss = fixture.AddType("Boss", elite, TypeAttributes.Public | TypeAttributes.Sealed);
		ManagedMethod unitTick = Game.FindMethod("Unit", "Tick");
		ManagedMethod eliteTick = fixture.AddMethod(elite, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);
		ManagedMethod bossTick = fixture.AddMethod(boss, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);

		using (Assert.Multiple())
		{
			await Assert.That(Find(eliteTick, unitTick, 0)).IsNull().Because("that is base.Tick()");
			await Assert.That(Find(eliteTick, eliteTick, 0)).IsEqualTo(StubReason.DirectCallToOverridableMethod).Because("this.Tick() can be Boss.Tick()");
			await Assert.That(Find(bossTick, unitTick, 0)).IsEqualTo(StubReason.DirectCallToOverridableMethod).Because("base.Tick() is Elite.Tick()");
			await Assert.That(Find(bossTick, bossTick, 0)).IsNull().Because("nothing derives from Boss");
			await Assert.That(Find((t, r) =>
			{
				r.CheckNotNull(0, Other(t));
				return r.Call(0, unitTick, [Other(t)]);
			})).IsEqualTo(StubReason.DirectCallToOverridableMethod);
		}
	}

	/// <summary>
	/// A value that is shared inside a term is written once for each use, which doubles with each level here.
	/// </summary>
	[Test]
	public async Task ExpressionsDoNotGrowWithoutLimit()
	{
		await Assert.That(Find(Game.Boolean, [Game.Int32, Game.Int32], (t, r) =>
		{
			Term condition = t.Equal(t.Argument(1, Game.Int32), t.Argument(2, Game.Int32));
			for (int i = 0; i < 40; i++)
			{
				Term first = t.Less(true, t.Add(t.Argument(1, Game.Int32), t.Constant((UInt128)i, 32)), t.Argument(2, Game.Int32));
				Term second = t.Less(true, t.Add(t.Argument(2, Game.Int32), t.Constant((UInt128)i, 32)), t.Argument(1, Game.Int32));
				condition = t.Xor(t.And(condition, first), t.And(t.Not(condition), second));
			}
			return t.ZeroExtend(condition, 8);
		})).IsEqualTo(StubReason.WorkLimit);
	}

	private StubReason? Find(ManagedMethod caller, ManagedMethod callee, int receiver)
	{
		return fixture.FindReason(caller, (t, r) => r.Call(0, callee, [t.Argument(receiver, caller.ArgumentTypes[receiver])]));
	}

	private StubReason? Find(Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return fixture.FindReason(method, lift);
	}

	private StubReason? Find(ManagedType? returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return fixture.FindReason(fixture.AddMethod("Other", returnType, parameters), lift);
	}

	private StubReason? Find(TermFactory terms, params ImmutableArray<LiftedBlock> blocks)
	{
		return fixture.FindReason(new LiftedMethod(method, terms, [], blocks));
	}

	private static LiftedBlock CreateBlock(int index, BlockExit exit)
	{
		return new LiftedBlock(index, 0, [], [], [], [], exit);
	}

	private static Term? Run(Action action)
	{
		action();
		return null;
	}

	private static Term? Ignore(Term? term)
	{
		return null;
	}

	private Term Self(TermFactory terms)
	{
		return terms.Argument(0, Game.Unit);
	}

	private Term Other(TermFactory terms)
	{
		return terms.Argument(1, Game.Unit);
	}
}
