using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class EffectRecorderTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private Term Self => terms.Argument(0, game.Unit);

	private Term Health => terms.FieldAddress(Self, game.FindField("Unit", "health"));

	[Test]
	public async Task ACallStartsANewEpoch()
	{
		EffectRecorder recorder = Create();
		Term before = recorder.Load(Health, game.Int32);
		recorder.Call(0, game.FindMethod("Unit", "Tick"), [Self]);
		Term after = recorder.Load(Health, game.Int32);

		await Assert.That(after).IsNotSameReferenceAs(before);
	}

	[Test]
	public async Task OnlyACallThatGetsItsAddressChangesAVariable()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		EffectRecorder recorder = Create();
		Term number = terms.VariableAddress(0, game.Int32);
		Term other = terms.VariableAddress(1, game.Int32);
		Term position = terms.FieldAddress(terms.VariableAddress(2, game.Point), game.FindField("Point", "X"));
		recorder.Store(0, number, game.Int32, terms.Constant(5, 32));
		recorder.Call(0, addTo, [Self, other]);
		Term kept = recorder.Load(number, game.Int32);
		Term changed = recorder.Load(other, game.Int32);
		recorder.Call(0, addTo, [Self, Health]);
		recorder.InitializeClass(0, game.Registry);
		Term keptLonger = recorder.Load(other, game.Int32);
		recorder.Call(0, addTo, [Self, number]);
		Term lost = recorder.Load(number, game.Int32);
		Term untouched = recorder.Load(position, game.Int32);
		recorder.Call(0, addTo, [Self, position]);

		using (Assert.Multiple())
		{
			await Assert.That(kept).IsSameReferenceAs(terms.Constant(5, 32));
			await Assert.That(changed.Kind).IsEqualTo(TermKind.Load);
			await Assert.That(keptLonger).IsSameReferenceAs(changed);
			await Assert.That(lost.Kind).IsEqualTo(TermKind.Load);
			await Assert.That(recorder.Load(position, game.Int32)).IsNotSameReferenceAs(untouched);
			await Assert.That(recorder.Load(number, game.Int32)).IsSameReferenceAs(lost);
		}
	}

	/// <summary>
	/// <c>before = number; number = health; use(number);</c> uses the health, although that was read at the start of the same epoch.
	/// </summary>
	/// <summary>
	/// No static constructor can see a variable of the frame, so it does not matter whether the variable gets its value before or after.
	/// </summary>
	[Test]
	public async Task AVariableIsFilledBeforeAClassInitialization()
	{
		Term position = terms.VariableAddress(0, game.Point);
		(Term X, Term Y) parts = (terms.FieldAddress(position, game.FindField("Point", "X")), terms.FieldAddress(position, game.FindField("Point", "Y")));
		EffectRecorder early = Create();
		early.Store(0, parts.X, game.Int32, terms.Constant(1, 32));
		early.Store(0, parts.Y, game.Int32, terms.Constant(2, 32));
		early.InitializeClass(0, game.Registry);
		early.InitializeClass(0, game.Unit);
		EffectRecorder late = Create();
		late.InitializeClass(0, game.Registry);
		late.Store(0, parts.X, game.Int32, terms.Constant(1, 32));
		late.InitializeClass(0, game.Unit);
		late.Store(0, parts.Y, game.Int32, terms.Constant(2, 32));

		using (Assert.Multiple())
		{
			await Assert.That(late.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.Store, EffectKind.ClassInitialization, EffectKind.ClassInitialization])).IsTrue();
			await Assert.That(late.Effects.Zip(early.Effects).All(p => p.First.IsSameAs(p.Second))).IsTrue();
			await Assert.That(late.Memory).IsSameReferenceAs(early.Memory);
			await Assert.That(late.Load(parts.X, game.Int32)).IsSameReferenceAs(terms.Constant(1, 32));
			await Assert.That(late.Load(Health, game.Int32)).IsSameReferenceAs(early.Load(Health, game.Int32));
		}
	}

	/// <summary>
	/// A static constructor can change every field, and a call can see a variable.
	/// </summary>
	[Test]
	public async Task EverythingElseStaysBehindAClassInitialization()
	{
		Term number = terms.VariableAddress(0, game.Int32);
		EffectRecorder read = Create();
		Term before = read.Load(Health, game.Int32);
		read.InitializeClass(0, game.Registry);
		Term after = read.Load(Health, game.Int32);
		read.Store(0, number, game.Int32, terms.Add(after, terms.Constant(1, 32)));
		EffectRecorder readBefore = Create();
		readBefore.InitializeClass(0, game.Registry);
		readBefore.Store(0, number, game.Int32, before);
		EffectRecorder field = Create();
		field.InitializeClass(0, game.Registry);
		field.Store(0, Health, game.Int32, terms.Constant(1, 32));
		EffectRecorder call = Create();
		call.InitializeClass(0, game.Registry);
		call.Call(0, game.FindMethod("Unit", "AddTo"), [Self, number]);
		call.Store(0, number, game.Int32, terms.Constant(1, 32));

		using (Assert.Multiple())
		{
			await Assert.That(read.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ClassInitialization, EffectKind.Store])).IsTrue().Because("the value was read behind it");
			await Assert.That(readBefore.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.ClassInitialization])).IsTrue().Because("the value was read before");
			await Assert.That(field.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ClassInitialization, EffectKind.Store])).IsTrue().Because("the static constructor can read a field");
			await Assert.That(call.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ClassInitialization, EffectKind.Call, EffectKind.Store])).IsTrue().Because("the call gets the address");
		}
	}

	[Test]
	public async Task AVariableHoldsWhatWasStoredThereLast()
	{
		EffectRecorder recorder = Create();
		Term number = terms.VariableAddress(0, game.Int32);
		Term before = recorder.Load(number, game.Int32);
		recorder.Call(0, game.FindMethod("Unit", "Attack"), [Self, Self]);
		Term health = recorder.Load(Health, game.Int32);
		recorder.Store(0, number, game.Int32, health);

		using (Assert.Multiple())
		{
			await Assert.That(recorder.Load(number, game.Int32)).IsSameReferenceAs(health);
			await Assert.That(recorder.Load(number, game.Int32)).IsNotSameReferenceAs(before);
			recorder.Call(0, game.FindMethod("Unit", "Attack"), [Self, Self]);
			await Assert.That(recorder.Load(number, game.Int32)).IsSameReferenceAs(health);
		}
	}

	/// <summary>
	/// <c>ref int found = ref Find(ref number); AddTo(ref found);</c> changes the number.
	/// </summary>
	[Test]
	public async Task AReturnedAddressCanLeadToAVariable()
	{
		ManagedType reference = game.Model.GetByReferenceType(game.Int32);
		MethodDefinition find = new("Find", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(reference.Signature, [reference.Signature]));
		game.Unit.Definition!.Methods.Add(find);
		EffectRecorder recorder = Create();
		Term number = terms.VariableAddress(0, game.Int32);
		Term found = recorder.Call(0, game.Model.GetManagedMethod(find), [Self, number])!;
		Term before = recorder.Load(number, game.Int32);
		recorder.Call(0, game.FindMethod("Unit", "AddTo"), [Self, found]);
		Term after = recorder.Load(number, game.Int32);
		recorder.Store(0, found, game.Int32, terms.Constant(7, 32));

		using (Assert.Multiple())
		{
			await Assert.That(after).IsNotSameReferenceAs(before);
			await Assert.That(recorder.Load(number, game.Int32)).IsNotSameReferenceAs(after);
		}
	}

	/// <summary>
	/// Nobody knows here what has happened in another block, or before a memory that this block does not have yet. So what a variable holds
	/// there is not the same as here, even if the numbers fit.
	/// </summary>
	[Test]
	[Arguments(5, 1)]
	[Arguments(5, 7)]
	[Arguments(3, 7)]
	[Arguments(3, 0x40000000)]
	public async Task AVariableIsNotReadEarlierInAnUnknownMemory(int block, int epoch)
	{
		EffectRecorder recorder = Create();
		Term number = terms.VariableAddress(0, game.Int32);
		recorder.Call(0, game.FindMethod("Unit", "Tick"), [Self]);
		recorder.Call(0, game.FindMethod("Unit", "Tick"), [Self]);
		Term unknown = terms.Load(terms.Memory(block, epoch), number, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(recorder.Load(terms.Memory(block, epoch), number, game.Int32)).IsSameReferenceAs(unknown);
			await Assert.That(recorder.ReadVariablesEarly(unknown, [])).IsSameReferenceAs(unknown);
			await Assert.That(recorder.Load(terms.Memory(3, 1), number, game.Int32)).IsSameReferenceAs(terms.Load(terms.Memory(3, 0), number, game.Int32)).Because("no call has changed it");
		}
	}

	[Test]
	public async Task ABarrierAndAClassInitializationStartANewEpoch()
	{
		EffectRecorder recorder = Create();
		Term first = recorder.Load(Health, game.Int32);
		recorder.MemoryBarrier(0);
		Term second = recorder.Load(Health, game.Int32);
		recorder.InitializeClass(0, game.Registry);
		Term third = recorder.Load(Health, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(second).IsNotSameReferenceAs(first);
			await Assert.That(third).IsNotSameReferenceAs(second);
		}
	}

	[Test]
	public async Task ChecksAndAllocationsKeepTheEpoch()
	{
		EffectRecorder recorder = Create();
		Term before = recorder.Load(Health, game.Int32);
		recorder.CheckNotNull(0, terms.Argument(1, game.Unit));
		recorder.ThrowIf(0, terms.IsZero(terms.Argument(2, game.Int32)), RuntimeException.DivideByZero);
		recorder.Allocate(0, game.Unit);
		recorder.AllocateArray(0, game.Model.GetArrayType(game.Int32), terms.Constant(3, 32));

		await Assert.That(recorder.Load(Health, game.Int32)).IsSameReferenceAs(before);
	}

	[Test]
	public async Task CreatingAnObjectRunsItsStaticConstructor()
	{
		EffectRecorder recorder = Create();
		Term before = recorder.Load(Health, game.Int32);
		recorder.Allocate(0, game.Registry);
		Term after = recorder.Load(Health, game.Int32);
		recorder.InitializeClass(0, game.Registry);
		recorder.Allocate(0, game.Registry);

		using (Assert.Multiple())
		{
			await Assert.That(after).IsNotSameReferenceAs(before).Because("the static constructor can change any field");
			await Assert.That(recorder.Effects.Select(e => e.Kind)).IsEquivalentTo([EffectKind.Allocate, EffectKind.Allocate]).Because("the class is initialized already");
			await Assert.That(recorder.Load(Health, game.Int32)).IsSameReferenceAs(after);
		}
	}

	[Test]
	public async Task BoxingAValueRunsItsStaticConstructorButAnArrayDoesNot()
	{
		TypeDefinition point = game.Point.Definition!;
		point.Methods.Add(new MethodDefinition(".cctor", MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateStatic(game.Scripts.CorLibTypeFactory.Void)));
		EffectRecorder recorder = Create();
		Term before = recorder.Load(Health, game.Int32);
		recorder.AllocateArray(0, game.Model.GetArrayType(game.Point), terms.Constant(3, 32));
		Term afterArray = recorder.Load(Health, game.Int32);
		recorder.Box(0, game.Point, terms.Argument(1, game.Point), game.Model.ObjectType);

		using (Assert.Multiple())
		{
			await Assert.That(afterArray).IsSameReferenceAs(before);
			await Assert.That(recorder.Load(Health, game.Int32)).IsNotSameReferenceAs(before);
			await Assert.That(recorder.InitializedClasses.Contains(game.Point)).IsTrue();
		}
	}

	[Test]
	public async Task AStoreIsSeenByLaterLoads()
	{
		EffectRecorder recorder = Create();
		Term value = terms.Argument(1, game.Int32);
		recorder.Store(7, Health, game.Int32, value);

		using (Assert.Multiple())
		{
			await Assert.That(recorder.Load(Health, game.Int32)).IsSameReferenceAs(value);
			await Assert.That(recorder.Effects[0].Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(recorder.Effects[0].Origin).IsEqualTo(7);
			await Assert.That(recorder.Effects[0].Arguments.SequenceEqual([Health, value])).IsTrue();
		}
	}

	[Test]
	public async Task RepeatedChecksAndInitializationsAreLeftOut()
	{
		EffectRecorder recorder = Create();
		Term other = terms.Argument(1, game.Unit);
		recorder.CheckNotNull(0, Self);
		recorder.CheckNotNull(0, other);
		recorder.CheckNotNull(0, other);
		recorder.CheckNotNull(0, recorder.Allocate(0, game.Unit));
		recorder.InitializeClass(0, game.Registry);
		recorder.InitializeClass(0, game.Registry);
		recorder.ThrowIf(0, terms.False, RuntimeException.Overflow);

		await Assert.That(recorder.Effects.Select(e => e.Kind)).IsEquivalentTo([EffectKind.NullCheck, EffectKind.Allocate, EffectKind.ClassInitialization]);
	}

	[Test]
	public async Task AConditionThatWouldHaveThrownIsRefuted()
	{
		EffectRecorder recorder = Create();
		Term isZero = terms.IsZero(terms.Argument(1, game.Int32));
		recorder.ThrowIf(0, isZero, RuntimeException.DivideByZero);
		recorder.Call(0, game.FindMethod("Unit", "Tick"), [Self]);
		// The condition is about a value, so nothing that happens in between can make it true.
		recorder.ThrowIf(0, isZero, RuntimeException.DivideByZero);
		recorder.ThrowIf(0, terms.IsZero(terms.Argument(2, game.Int32)), RuntimeException.DivideByZero);

		using (Assert.Multiple())
		{
			await Assert.That(recorder.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.ThrowIf, EffectKind.Call, EffectKind.ThrowIf])).IsTrue();
			await Assert.That(recorder.RefutedConditions.Contains(isZero)).IsTrue();
			await Assert.That(recorder.RefutedConditions.Contains(terms.Not(isZero))).IsFalse();
		}
	}

	[Test]
	public async Task ResultsAreNumberedInOrder()
	{
		EffectRecorder recorder = Create();
		Term unit = recorder.Allocate(0, game.Unit);
		Term? nothing = recorder.Call(0, game.FindMethod("Unit", ".ctor"), [unit]);
		Term? health = recorder.Call(0, game.FindMethod("Unit", "GetHealth"), [unit]);
		Term? alive = recorder.Call(0, game.FindMethod("Unit", "IsAlive"), [unit]);

		using (Assert.Multiple())
		{
			await Assert.That(nothing).IsNull();
			await Assert.That(unit).IsSameReferenceAs(terms.Result(3, 0, game.Unit));
			await Assert.That(health).IsSameReferenceAs(terms.Result(3, 1, game.Int32));
			await Assert.That(alive).IsSameReferenceAs(terms.Result(3, 2, game.Boolean));
		}
	}

	[Test]
	public async Task TwoSidesThatDoTheSameHaveTheSameEffects()
	{
		// The native side knows how the callee was found, and both have their own origins.
		EffectRecorder native = Create();
		EffectRecorder managed = Create();
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		native.Call(0x180001000, tick, [Self], CalleeEvidence.SoleOwner);
		managed.Call(2, tick, [Self]);
		managed.VirtualCall(3, tick, [Self]);

		using (Assert.Multiple())
		{
			await Assert.That(native.Effects[0].IsSameAs(managed.Effects[0])).IsTrue();
			await Assert.That(native.Effects[0].IsSameAs(managed.Effects[1])).IsFalse().Because("a virtual call can reach another method");
		}
	}

	[Test]
	public async Task ArgumentsMustFitTheMethod()
	{
		EffectRecorder recorder = Create();
		ManagedMethod setHealth = game.FindMethod("Unit", "SetHealth");

		using (Assert.Multiple())
		{
			await Assert.That(() => recorder.Call(0, setHealth, [Self])).Throws<ArgumentException>();
			await Assert.That(() => recorder.Call(0, setHealth, [Self, terms.Constant(1, 64)])).Throws<ArgumentException>();
		}
	}

	[Test]
	public async Task TheMemoryChangesWithStoresAndEpochs()
	{
		EffectRecorder recorder = Create();
		Term start = recorder.Memory;
		recorder.CheckNotNull(0, terms.Argument(1, game.Unit));
		Term afterCheck = recorder.Memory;
		recorder.Store(0, Health, game.Int32, terms.Constant(1, 32));
		Term afterStore = recorder.Memory;
		recorder.Call(0, game.FindMethod("Unit", "Tick"), [Self]);

		using (Assert.Multiple())
		{
			await Assert.That(afterCheck).IsSameReferenceAs(start);
			await Assert.That(afterStore.Kind).IsEqualTo(TermKind.MemoryUpdate);
			await Assert.That(recorder.Memory.Kind).IsEqualTo(TermKind.Memory);
			await Assert.That(recorder.Memory).IsNotSameReferenceAs(start);
		}
	}

	private EffectRecorder Create()
	{
		return new EffectRecorder(terms, 3, [Self], []);
	}
}
