using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

internal class CalleeResolverTests
{
	private const ulong Address = 0x1000;
	private readonly FixedConstants constants = [];
	private readonly EmissionFixture fixture = new();
	private readonly FixedMethods methods = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly RegisterArguments arguments;
	private readonly TypeDefinition tower;
	private readonly ManagedMethod caller;

	private SampleGame Game => fixture.Game;

	private Term Self => terms.Argument(0, caller.ArgumentTypes[0]);

	public CalleeResolverTests()
	{
		arguments = new RegisterArguments(terms);
		tower = fixture.AddType("Tower", Game.FindType("Entity").Definition!);
		caller = fixture.AddMethod(tower, "Run", MethodAttributes.Public, null, Game.Unit, Game.Int32, Game.Model.StringType);
	}

	[Test]
	public async Task TheOnlyOwnerIsTheCallee()
	{
		ManagedMethod setHealth = Game.FindMethod("Unit", "SetHealth");
		methods.Add(Address, setHealth);
		Term unit = terms.Argument(1, Game.Unit);
		arguments.Set(Register.RCX, unit).Set(Register.RDX, terms.Argument(2, Game.Int32));

		CalleeResolution resolution = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(setHealth);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.SoleOwner);
			await Assert.That(resolution.Arguments.SequenceEqual([unit, terms.Argument(2, Game.Int32)])).IsTrue();
		}
	}

	[Test]
	public async Task AnArgumentThatWasNeverSetIsNoArgument()
	{
		methods.Add(Address, Game.FindMethod("Unit", "SetHealth"));
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));

		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.NoMatchingCallee);
	}

	[Test]
	public async Task AnAddressWithoutOwnersHasNoCallee()
	{
		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.NoMatchingCallee);
	}

	/// <summary>
	/// Both methods return a field at the same offset, and the caller passes an object that has both types.
	/// </summary>
	[Test]
	public async Task ThePassedMethodInfoNamesTheCallee()
	{
		ManagedMethod first = Game.FindMethod("Unit", "GetHealth");
		ManagedMethod second = fixture.AddMethod("GetArmor", Game.Int32);
		methods.Add(Address, first, second);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));

		StubReason? without = FindReason(caller);
		arguments.Set(Register.RDX, terms.MethodHandle(second));
		CalleeResolution resolution = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(without).IsEqualTo(StubReason.AmbiguousCallee);
			await Assert.That(resolution.Method).IsSameReferenceAs(second);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.MethodInfo);
			await Assert.That(resolution.Arguments.Length).IsEqualTo(1);
		}
	}

	/// <summary>
	/// The handle is read where each method expects it, so the argument of one is not taken for the handle of another.
	/// </summary>
	[Test]
	public async Task AMethodInfoAtAnotherPlaceSaysNothing()
	{
		ManagedMethod first = Game.FindMethod("Unit", "GetHealth");
		ManagedMethod second = fixture.AddMethod("GetArmor", Game.Int32);
		methods.Add(Address, first, second);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit)).Set(Register.R8, terms.MethodHandle(second));

		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee);
	}

	[Test]
	public async Task TheTypesOfTheArgumentsNameTheCallee()
	{
		ManagedMethod takesUnit = AddStatic("Add", Game.Unit);
		ManagedMethod takesText = AddStatic("Print", Game.Model.StringType);
		methods.Add(Address, takesUnit, takesText);
		arguments.Set(Register.RCX, terms.Argument(3, Game.Model.StringType));

		CalleeResolution resolution = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(takesText);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.ArgumentTypes);
		}
	}

	/// <summary>
	/// An address is only read as that of a location with the type of the parameter, so methods with other types never share a reading.
	/// </summary>
	[Test]
	public async Task TheLocationOfAnArgumentNamesTheCallee()
	{
		ManagedType unitReference = Game.Model.GetByReferenceType(Game.Unit);
		ManagedType textReference = Game.Model.GetByReferenceType(Game.Model.StringType);
		ManagedMethod takesUnit = AddStatic("Replace", unitReference);
		ManagedMethod takesText = AddStatic("Rename", textReference);
		ManagedMethod takesOtherText = AddStatic("Translate", textReference);
		methods.Add(Address, takesUnit, takesText);
		methods.Add(Address + 0x10, takesUnit, takesText, takesOtherText);
		CalleeResolver resolver = CreateResolver(methods);
		arguments.Set(Register.RCX, terms.Argument(4, textReference));

		CalleeResolution byType = resolver.Resolve(new CallSite(caller, 0, Address, arguments));
		arguments.Set(Register.RDX, terms.MethodHandle(takesOtherText));
		CalleeResolution byHandle = resolver.Resolve(new CallSite(caller, 0, Address + 0x10, arguments));

		using (Assert.Multiple())
		{
			await Assert.That(byType.Method).IsSameReferenceAs(takesText);
			await Assert.That(byType.Evidence).IsEqualTo(CalleeEvidence.ArgumentTypes);
			await Assert.That(byHandle.Method).IsSameReferenceAs(takesOtherText);
			await Assert.That(byHandle.Evidence).IsEqualTo(CalleeEvidence.MethodInfo);
		}
	}

	/// <summary>
	/// Shared code finds instances in its generic context that the metadata names nowhere else. They have the code of a listed one.
	/// </summary>
	[Test]
	public async Task AnInstanceThatIsNowhereListedIsNamedByItsMethodInfo()
	{
		TypeDefinition box = Game.FindType("Box`1").Definition!;
		ManagedMethod create = fixture.AddMethod(box, "Create", MethodAttributes.Public | MethodAttributes.Static, null, Game.Int32);
		ManagedMethod ofObjects = GetInstance(box, "Create", Game.Model.ObjectType);
		ManagedMethod ofShared = Game.Model.GetManagedMethod(Game.Model.GetInstance(box, [Game.Model.GetSharedReference(box.GenericParameters[0])]), create.Definition, []);
		ManagedMethod elsewhere = GetInstance(box, "Create", Game.Int32);
		methods.Add(Address, ofObjects);
		methods.Add(Address + 0x10, ofObjects, AddStatic("Count", Game.Int32));
		methods.AddUnlisted(Address, ofShared);
		methods.AddUnlisted(Address + 0x20, elsewhere);
		arguments.Set(Register.RCX, terms.Constant(1, 64)).Set(Register.RDX, terms.MethodHandle(ofShared));
		CalleeResolution resolution = Resolve(caller);
		arguments.Set(Register.RDX, terms.MethodHandle(elsewhere));

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(ofShared);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.MethodInfo);
			await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee).Because("the code of that instance is somewhere else");
		}
	}

	/// <summary>
	/// Nothing may be ruled out that is possible, because the last method that is left counts as proven.
	/// </summary>
	[Test]
	public async Task AMethodIsOnlyRuledOutIfItIsImpossible()
	{
		ManagedMethod takesObject = AddStatic("Log", Game.Model.ObjectType);
		ManagedMethod takesText = AddStatic("Print", Game.Model.StringType);
		ManagedMethod takesNumber = AddStatic("Count", Game.Int32);
		ManagedMethod takesReal = AddStatic("Scale", Game.Single);
		ManagedMethod takesNothing = AddStatic("Clear");

		using (Assert.Multiple())
		{
			await Assert.That(Find([takesObject, takesText], terms.StringLiteral("a"))).IsEqualTo(StubReason.AmbiguousCallee).Because("a string is an object");
			await Assert.That(Find([AddStatic("Enlist", Game.Unit), takesText], terms.Null())).IsEqualTo(StubReason.AmbiguousCallee).Because("null has every type");
			await Assert.That(Find([takesNumber, takesText], terms.Null())).IsEqualTo(StubReason.AmbiguousCallee).Because("null is also a number");
			await Assert.That(Find([takesNumber, takesText], terms.Constant(5, 64))).IsNull().Because("5 is not a string");
			await Assert.That(Find([takesNumber, takesText], terms.Argument(1, Game.Unit))).IsEqualTo(StubReason.NoMatchingCallee);
			await Assert.That(Find([takesReal, takesText], terms.StringLiteral("a"))).IsNull().Because("nothing is in the register for real numbers");
			await Assert.That(Find([takesNothing, takesText], terms.StringLiteral("a"))).IsEqualTo(StubReason.AmbiguousCallee).Because("the register can hold an older value");
			await Assert.That(Find([Game.FindMethod("Unit", "GetHealth"), takesNumber], terms.Constant(0, 64))).IsNull().Because("no method is called on null");
		}

		StubReason? Find(ManagedMethod[] owners, Term argument)
		{
			FixedMethods addresses = new();
			addresses.Add(Address, [.. owners]);
			return FindReasonWith(CreateResolver(addresses), caller, new RegisterArguments(terms).Set(Register.RCX, argument));
		}
	}

	[Test]
	public async Task AMethodWithUnknownArgumentsStaysPossible()
	{
		ManagedMethod takesText = AddStatic("Print", Game.Model.StringType);
		ManagedMethod takesPoint = AddStatic("Move", Game.Point);
		methods.Add(Address, takesText, takesPoint);
		arguments.Set(Register.RCX, terms.StringLiteral("a"));

		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee).Because("the convention of the samples has no structures");
	}

	/// <summary>
	/// A method with an argument that cannot be read may be the callee. That is no reason to give up on calls that something else
	/// decides.
	/// </summary>
	[Test]
	public async Task ACandidateWhoseArgumentsCannotBeReadStaysPossible()
	{
		ManagedMethod constructor = AddConstructor();
		ManagedMethod entityConstructor = Game.FindMethod("Entity", ".ctor");
		ManagedMethod takesNumber = AddStatic("Count", Game.Int32);
		methods.Add(Address, entityConstructor, takesNumber);
		arguments.Set(Register.RCX, Self).Hide(Game.Int32);

		CalleeResolution resolution = Resolve(constructor);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(entityConstructor);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.BaseConstructor).Because("the types of the arguments do not rule out the other method");
			await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee);
		}
	}

	[Test]
	public async Task AMethodThatTheCallerCannotNameIsNotTheCallee()
	{
		ManagedMethod open = Game.FindMethod("Unit", "GetHealth");
		ManagedMethod hidden = fixture.AddMethod(Game.Unit.Definition!, "GetArmor", MethodAttributes.Private, Game.Int32);
		methods.Add(Address, open, hidden);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));

		CalleeResolution resolution = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(open);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.Accessibility);
			await Assert.That(FindReason(Game.FindMethod("Unit", "Enlist"))).IsEqualTo(StubReason.AmbiguousCallee).Because("the class itself can name both");
		}
	}

	/// <summary>
	/// The linker can make another copy of a function that several methods share. The call then goes to an address without an owner.
	/// </summary>
	[Test]
	public async Task AFunctionThatRepeatsSeveralMethodsIsOneOfThem()
	{
		const ulong Copy = Address + 0x100;
		ManagedMethod open = Game.FindMethod("Unit", "GetHealth");
		ManagedMethod hidden = fixture.AddMethod(Game.Unit.Definition!, "GetArmor", MethodAttributes.Private, Game.Int32);
		methods.Add(Address, hidden);
		methods.Add(Address + 0x10, open);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));
		CallSite site = CreateSite(caller, arguments) with { Target = Copy };

		using (Assert.Multiple())
		{
			await Assert.That(CreateResolver(methods).Resolve(site with { Originals = [Address, Address + 0x10] }).Method).IsSameReferenceAs(open);
			await Assert.That(() => CreateResolver(methods).Resolve(site)).Throws<StubException>().Because("nothing is known about the function");
		}
	}

	/// <summary>
	/// The constructor of the type of a new object was put into the caller if only one of a base type is at the address.
	/// </summary>
	[Test]
	public async Task TheFirstCallOnANewObjectIsItsConstructor()
	{
		ManagedMethod entityConstructor = Game.FindMethod("Entity", ".ctor");
		ManagedMethod unitConstructor = Game.FindMethod("Unit", ".ctor");
		ManagedMethod takesObject = AddStatic("Log", Game.Model.ObjectType);
		ManagedMethod reset = fixture.AddMethod(Game.FindType("Entity").Definition!, "Reset", MethodAttributes.Public, null);
		Term unit = terms.Result(0, 0, Game.Unit);
		arguments.Set(Register.RCX, unit);

		using (Assert.Multiple())
		{
			await Assert.That(Find(unit, takesObject, Game.ObjectConstructor, entityConstructor, unitConstructor)).IsSameReferenceAs(unitConstructor);
			await Assert.That(Find(unit, takesObject, reset, Game.ObjectConstructor, entityConstructor)).IsSameReferenceAs(entityConstructor);
			await Assert.That(Find(unit, takesObject, Game.ObjectConstructor)).IsSameReferenceAs(Game.ObjectConstructor);
			await Assert.That(Find(null, takesObject, Game.ObjectConstructor)).IsNull().Because("the object has been constructed before");
			await Assert.That(Find(terms.Result(0, 1, Game.Unit), takesObject, Game.ObjectConstructor)).IsNull().Because("that is another object");
		}

		ManagedMethod? Find(Term? unconstructed, params ManagedMethod[] owners)
		{
			FixedMethods addresses = new();
			addresses.Add(Address, [.. owners]);
			try
			{
				CallSite site = new(caller, 0, Address, arguments) { Unconstructed = unconstructed is null ? [] : [unconstructed] };
				CalleeResolution resolution = CreateResolver(addresses).Resolve(site);
				return resolution.Evidence is CalleeEvidence.NewObject ? resolution.Method : null;
			}
			catch (StubException exception) when (exception.Reason is StubReason.AmbiguousCallee)
			{
				return null;
			}
		}
	}

	/// <summary>
	/// <c>Application.isEditor</c> is false in every player, but the source of a method that always returns false has never named it.
	/// </summary>
	[Test]
	public async Task AConstantDoesNotGetItsNameFromALibrary()
	{
		TypeDefinition mathf = Game.AddNumberMethods().TopLevelTypes.Single(t => t.Name == "Mathf");
		ManagedMethod engine = fixture.AddMethod(mathf, "IsEditor", MethodAttributes.Public | MethodAttributes.Static, Game.Boolean);
		ManagedMethod other = fixture.AddMethod(mathf, "IsVisible", MethodAttributes.Private | MethodAttributes.Static, Game.Boolean);
		methods.Add(Address, engine, other);
		CalleeEvidence before = Resolve(caller).Evidence;
		constants.Add(engine);
		StubReason? alone = FindReason(caller);
		ManagedMethod own = AddStatic("IsLocked");
		FixedMethods both = new();
		both.Add(Address, engine, other, own);

		using (Assert.Multiple())
		{
			await Assert.That(before).IsEqualTo(CalleeEvidence.Accessibility).Because("a function that does something is the same everywhere");
			await Assert.That(alone).IsEqualTo(StubReason.AmbiguousCallee);
			await Assert.That(CreateResolver(both).Resolve(CreateSite(caller, arguments)).Method).IsSameReferenceAs(own);
		}
	}

	/// <summary>
	/// <c>Boss.Tick</c> has the code of <c>Elite.Tick</c> inside, so what is left is the call of <c>Unit.Tick</c>. It has no name in the source
	/// of <c>Boss</c>, but another method with the same code would be wrong.
	/// </summary>
	[Test]
	public async Task AnOverrideCallsWhatItsBaseTypeOverrides()
	{
		TypeDefinition elite = fixture.AddType("Elite", Game.Unit.Definition!);
		fixture.AddMethod(elite, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);
		TypeDefinition boss = fixture.AddType("Boss", elite);
		ManagedMethod bossTick = fixture.AddMethod(boss, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);
		ManagedMethod bossTock = fixture.AddMethod(boss, "Tock", MethodAttributes.Public | MethodAttributes.Virtual, null);
		ManagedMethod tick = Game.FindMethod("Unit", "Tick");
		ManagedMethod enlist = Game.FindMethod("Unit", "Enlist");
		methods.Add(Address, tick, enlist);
		arguments.Set(Register.RCX, terms.Argument(0, bossTick.Owner));

		using (Assert.Multiple())
		{
			await Assert.That(Resolve(bossTick).Method).IsSameReferenceAs(tick);
			await Assert.That(Resolve(bossTick).Evidence).IsEqualTo(CalleeEvidence.BaseMethod);
			await Assert.That(Resolve(bossTock).Method).IsSameReferenceAs(enlist).Because("only an override says base.Tick()");
		}
	}

	/// <summary>
	/// An override that passes its arguments on calls the method that it overrides, although others have the same code.
	/// </summary>
	[Test]
	public async Task AnOverrideCallsWhatItOverrides()
	{
		TypeDefinition elite = fixture.AddType("Elite", Game.Unit.Definition!);
		ManagedMethod eliteTick = fixture.AddMethod(elite, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);
		ManagedMethod other = fixture.AddMethod(elite, "Tock", MethodAttributes.Public | MethodAttributes.Virtual, null);
		ManagedMethod tick = Game.FindMethod("Unit", "Tick");
		methods.Add(Address, tick, Game.FindMethod("Unit", "Enlist"));
		arguments.Set(Register.RCX, terms.Argument(0, eliteTick.Owner));

		CalleeResolution resolution = Resolve(eliteTick);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(tick);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.BaseMethod);
			await Assert.That(FindReason(Game.FindMethod("Unit", "Describe"))).IsNull().Because("a method of the class would call the other one through the table");
			await Assert.That(FindReason(other)).IsEqualTo(StubReason.AmbiguousCallee).Because("another method can call both");
		}
	}

	[Test]
	public async Task WhatNoCompilerCallsDirectlyIsNotTheCallee()
	{
		TypeDefinition worker = fixture.AddType("Worker", Game.FindType("Entity").Definition!);
		worker.IsSealed = true;
		ManagedMethod constructor = fixture.AddMethod(worker, ".ctor", MethodAttributes.Public, null);
		ManagedMethod getNumber = fixture.AddMethod(worker, "GetNumber", MethodAttributes.Public, Game.Int32);
		ManagedMethod getHashCode = fixture.AddMethod(worker, "GetHashCode", MethodAttributes.Public | MethodAttributes.Virtual, Game.Int32);
		methods.Add(Address, constructor, getHashCode, getNumber);
		arguments.Set(Register.RCX, terms.Argument(1, getNumber.Owner));

		CalleeResolution resolution = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(getNumber).Because("the other two are an override and a constructor");
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.Habit);
		}
	}

	[Test]
	public async Task AnObsoleteMethodIsNotTheCallee()
	{
		ManagedMethod start = AddStatic("StartRoutine", Game.Unit);
		ManagedMethod old = AddStatic("StartRoutineAuto", Game.Unit);
		methods.Add(Address, old, start);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));

		StubReason? without = FindReason(caller);
		TypeDefinition attribute = Game.GetCore().AddType("System", "ObsoleteAttribute");
		MethodDefinition constructor = attribute.AddMethod(".ctor", 0, Game.GetCore().CorLibTypeFactory.Void);
		old.Definition.CustomAttributes.Add(new CustomAttribute(constructor));

		using (Assert.Multiple())
		{
			await Assert.That(without).IsEqualTo(StubReason.AmbiguousCallee);
			await Assert.That(Resolve(caller).Method).IsSameReferenceAs(start);
		}
	}

	[Test]
	public async Task AnOperatorIsTheUsualNameForWhatItDoes()
	{
		ManagedMethod equals = AddStatic("Equals", Game.Unit, Game.Unit);
		ManagedMethod equality = AddStatic("op_Equality", Game.Unit, Game.Unit);
		ManagedMethod compare = AddStatic("Compare", Game.Unit, Game.Unit);
		methods.Add(Address, equals, equality);
		methods.Add(Address + 0x10, equals, compare);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit)).Set(Register.RDX, terms.Argument(1, Game.Unit));

		using (Assert.Multiple())
		{
			await Assert.That(Resolve(caller).Method).IsSameReferenceAs(equality);
			await Assert.That(CreateResolver(methods).Resolve(new CallSite(caller, 0, Address + 0x10, arguments)).Evidence).IsEqualTo(CalleeEvidence.SameCode);
		}
	}

	/// <summary>
	/// The machine sees no difference between numbers of one size, but the source would need a cast.
	/// </summary>
	[Test]
	public async Task ANumberHasTheTypeOfTheParameter()
	{
		ManagedMethod takesInt = AddStatic("Write", Game.Int32);
		ManagedMethod takesUInt = AddStatic("Write", Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.UInt32));
		methods.Add(Address, takesUInt, takesInt);
		arguments.Set(Register.RCX, terms.Argument(2, Game.Int32));

		ManagedMethod typed = Resolve(caller).Method;
		arguments.Set(Register.RCX, terms.Add(terms.Argument(2, Game.Int32), terms.Constant(1, 32)));

		using (Assert.Multiple())
		{
			await Assert.That(typed).IsSameReferenceAs(takesInt);
			await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee).Because("a sum has no type");
		}
	}

	/// <summary>
	/// All methods at the address do the same, so one is as right as the other. The order does not depend on the one of the metadata.
	/// </summary>
	[Test]
	public async Task OneOfSeveralMethodsIsTakenInAFixedOrder()
	{
		ManagedMethod ofObject = Game.FindMethod("Unit", "GetHealth");
		ManagedMethod other = fixture.AddMethod("GetArmor", Game.Int32);
		ManagedMethod near = fixture.AddMethod(tower, "Count", MethodAttributes.Public | MethodAttributes.Static, Game.Int32);
		ManagedMethod unusual = fixture.AddMethod(tower, "CountAll", MethodAttributes.Public | MethodAttributes.Static, Game.Model.GetManagedType(Game.Scripts.CorLibTypeFactory.UInt32));
		ManagedMethod far = Game.FindMethod("Unit", "GetCount");
		ManagedMethod takesObject = AddStatic("Log", Game.Model.ObjectType);
		ManagedMethod takesUnit = AddStatic("Add", Game.Unit);
		Term unit = terms.Argument(1, Game.Unit);

		using (Assert.Multiple())
		{
			await Assert.That(Find(unit, near, ofObject)).IsSameReferenceAs(ofObject).Because("it uses the object that is passed");
			await Assert.That(Find(unit, near, ofObject, other)).IsSameReferenceAs(ofObject).Because("it comes first in the metadata");
			await Assert.That(Find(unit, takesObject, takesUnit)).IsSameReferenceAs(takesUnit).Because("the object needs no conversion");
			await Assert.That(Find(terms.Constant(1, 64), far, unusual, near)).IsSameReferenceAs(near);
			await Assert.That(Find(terms.Constant(1, 64), near, unusual, far)).IsSameReferenceAs(near);
		}

		ManagedMethod Find(Term argument, params ManagedMethod[] owners)
		{
			FixedMethods addresses = new();
			addresses.Add(Address, [.. owners]);
			CalleeResolution resolution = CreateResolver(addresses).Resolve(CreateSite(caller, new RegisterArguments(terms).Set(Register.RCX, argument)));
			return resolution.Evidence is CalleeEvidence.SameCode ? resolution.Method : throw new InvalidOperationException(resolution.Evidence.ToString());
		}
	}

	/// <summary>
	/// Behind the last argument comes the <c>MethodInfo</c>, which is null for a method that is not generic.
	/// </summary>
	[Test]
	public async Task ThePlaceOfTheMethodInfoTellsTheNumberOfArguments()
	{
		ManagedMethod takesText = AddStatic("Print", Game.Model.StringType);
		ManagedMethod takesNothing = AddStatic("Clear");
		methods.Add(Address, takesText, takesNothing);
		arguments.Set(Register.RCX, terms.Null());

		ManagedMethod withoutArguments = Resolve(caller).Method;
		arguments.Set(Register.RCX, terms.StringLiteral("a")).Set(Register.RDX, terms.Null());
		CalleeResolution withText = Resolve(caller);

		using (Assert.Multiple())
		{
			await Assert.That(withoutArguments).IsSameReferenceAs(takesNothing);
			await Assert.That(withText.Method).IsSameReferenceAs(takesText);
			await Assert.That(withText.Evidence).IsEqualTo(CalleeEvidence.Habit);
		}
	}

	/// <summary>
	/// The source calls these through the table or not at all, so the same text would mean something else.
	/// </summary>
	[Test]
	public async Task NoMethodIsTakenThatTheSourceCannotCallDirectly()
	{
		ManagedMethod tick = Game.FindMethod("Unit", "Tick");
		ManagedMethod tock = fixture.AddMethod(Game.Unit.Definition!, "Tock", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot, null);
		methods.Add(Address, tick, tock);
		arguments.Set(Register.RCX, terms.Argument(1, Game.Unit));

		await Assert.That(() => Resolve(caller)).Throws<StubException>();
	}

	[Test]
	public async Task AClassThatWasNotInitializedIsNotTheOne()
	{
		TypeDefinition clock = fixture.AddType("Clock", Game.FindType("Entity").Definition!);
		fixture.AddMethod(clock, ".cctor", MethodAttributes.Private | MethodAttributes.Static, null);
		ManagedMethod start = fixture.AddMethod(clock, "Start", MethodAttributes.Public | MethodAttributes.Static, null);
		ManagedMethod reset = AddStatic("Reset");
		ManagedMethod clear = AddStatic("Clear");
		methods.Add(Address, start, reset);
		methods.Add(Address + 0x10, start, reset, clear);
		CalleeResolver resolver = CreateResolver(methods);

		using (Assert.Multiple())
		{
			await Assert.That(resolver.Resolve(new CallSite(caller, 0, Address, arguments)).Method).IsSameReferenceAs(reset);
			await Assert.That(resolver.Resolve(new CallSite(caller, 0, Address, arguments)).Evidence).IsEqualTo(CalleeEvidence.Habit);
			await Assert.That(resolver.Resolve(new CallSite(caller, 0, Address + 0x10, arguments)).Method).IsSameReferenceAs(reset);
			await Assert.That(resolver.Resolve(new CallSite(caller, 0, Address + 0x10, arguments) { Initialized = new HashSet<ManagedType> { start.Owner }, LastInitialized = start.Owner }).Method)
				.IsSameReferenceAs(start).Because("nothing else needs the class");
		}
	}

	[Test]
	public async Task TheUseOfTheResultNamesTheCallee()
	{
		ManagedMethod getFlag = fixture.AddMethod(tower, "IsOpen", MethodAttributes.Public | MethodAttributes.Static, Game.Boolean);
		ManagedMethod getNumber = fixture.AddMethod(tower, "Count", MethodAttributes.Public | MethodAttributes.Static, Game.Int32);
		ManagedMethod getUnit = fixture.AddMethod(tower, "FindUnit", MethodAttributes.Public | MethodAttributes.Static, Game.Unit);
		methods.Add(Address, getFlag, getNumber, getUnit);
		CalleeResolver resolver = CreateResolver(methods);

		using (Assert.Multiple())
		{
			await Assert.That(Find(new ResultUse(8, false, null))).IsSameReferenceAs(getFlag);
			await Assert.That(Find(new ResultUse(32, false, null))).IsSameReferenceAs(getNumber);
			await Assert.That(Find(new ResultUse(64, false, null))).IsSameReferenceAs(getUnit);
		}

		ManagedMethod Find(ResultUse use)
		{
			CalleeResolution resolution = resolver.Resolve(new CallSite(caller, 0, Address, arguments) { Use = use });
			return resolution.Evidence is CalleeEvidence.Habit ? resolution.Method : throw new InvalidOperationException(resolution.Evidence.ToString());
		}
	}

	[Test]
	public async Task AConstructorWithUnknownArgumentsIsNotCertain()
	{
		ManagedMethod constructor = Game.FindMethod("Unit", ".ctor");
		ManagedMethod other = fixture.AddMethod(Game.Unit.Definition!, ".ctor", MethodAttributes.Public, null, Game.Point);
		Term unit = terms.Result(0, 0, Game.Unit);
		methods.Add(Address, constructor, other);
		arguments.Set(Register.RCX, unit);
		CallSite site = new(caller, 0, Address, arguments) { Unconstructed = [unit] };

		CalleeResolution resolution = CreateResolver(methods).Resolve(site);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(constructor).Because("the arguments of the other one cannot be written");
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.SameCode);
		}
	}

	/// <summary>
	/// The constructors of <c>Entity</c> and <c>Object</c> have the same code as each other and as an empty method.
	/// </summary>
	[Test]
	public async Task AConstructorCallsTheConstructorOfItsBase()
	{
		ManagedMethod constructor = AddConstructor();
		ManagedMethod entityConstructor = Game.FindMethod("Entity", ".ctor");
		ManagedMethod reset = fixture.AddMethod(Game.FindType("Entity").Definition!, "Reset", MethodAttributes.Public, null);
		methods.Add(Address, Game.ObjectConstructor, entityConstructor, reset);
		arguments.Set(Register.RCX, Self);

		CalleeResolution resolution = Resolve(constructor);

		using (Assert.Multiple())
		{
			await Assert.That(resolution.Method).IsSameReferenceAs(entityConstructor);
			await Assert.That(resolution.Evidence).IsEqualTo(CalleeEvidence.BaseConstructor);
			await Assert.That(Resolve(caller).Method).IsSameReferenceAs(reset).Because("another method of the class calls no constructor");
		}
	}

	[Test]
	public async Task AConstructorOfTheSameTypeCompetesWithTheBase()
	{
		ManagedMethod sibling = AddConstructor();
		ManagedMethod constructor = AddConstructor(Game.Int32);
		methods.Add(Address, Game.FindMethod("Entity", ".ctor"), sibling);
		arguments.Set(Register.RCX, Self);

		await Assert.That(FindReason(constructor)).IsEqualTo(StubReason.AmbiguousCallee).Because("it could be this() or base()");
	}

	[Test]
	public async Task AConstructorForAnotherObjectIsNotTheBase()
	{
		ManagedMethod constructor = AddConstructor(Game.FindType("Entity"));
		methods.Add(Address, Game.ObjectConstructor, Game.FindMethod("Entity", ".ctor"));
		arguments.Set(Register.RCX, terms.Argument(1, Game.FindType("Entity")));

		await Assert.That(FindReason(constructor)).IsEqualTo(StubReason.AmbiguousCallee);
	}

	[Test]
	public async Task AVirtualMethodIsOnlyCalledDirectlyOnTheBase()
	{
		TypeDefinition elite = fixture.AddType("Elite", Game.Unit.Definition!);
		ManagedMethod eliteTick = fixture.AddMethod(elite, "Tick", MethodAttributes.Public | MethodAttributes.Virtual, null);
		methods.Add(Address, Game.FindMethod("Unit", "Tick"));

		CalleeResolver resolver = CreateResolver(methods);

		using (Assert.Multiple())
		{
			await Assert.That(FindReasonWith(resolver, eliteTick, new RegisterArguments(terms).Set(Register.RCX, terms.Argument(0, eliteTick.Owner)))).IsNull();
			await Assert.That(FindReasonWith(resolver, caller, new RegisterArguments(terms).Set(Register.RCX, terms.Argument(1, Game.Unit)))).IsEqualTo(StubReason.DirectCallToOverridableMethod);
			await Assert.That(FindReasonWith(resolver, Game.FindMethod("Unit", "Enlist"), new RegisterArguments(terms).Set(Register.RCX, terms.Argument(0, Game.Unit)))).IsEqualTo(StubReason.DirectCallToOverridableMethod).Because("a call on this goes through the table");
		}
	}

	/// <summary>
	/// Instances for reference types share their code, and only the ones that the metadata names are listed as owners.
	/// </summary>
	[Test]
	public async Task TheObjectTellsWhichInstanceOfSharedCodeItIs()
	{
		TypeDefinition box = Game.FindType("Box`1").Definition!;
		// With this, a box of units can be used as a box of objects, as it is for many delegates.
		box.GenericParameters[0].Attributes = GenericParameterAttributes.Covariant;
		ManagedMethod ofObjects = GetInstance(box, "Get", Game.Model.ObjectType);
		ManagedMethod ofUnits = GetInstance(box, "Get", Game.Unit);
		ManagedMethod ofTexts = GetInstance(box, "Get", Game.Model.StringType);
		methods.Add(Address, ofObjects);
		methods.AddUnlisted(Address, ofUnits);

		using (Assert.Multiple())
		{
			await Assert.That(Resolve(ofUnits.Owner).Method).IsSameReferenceAs(ofUnits);
			await Assert.That(Resolve(ofObjects.Owner).Method).IsSameReferenceAs(ofObjects);
			await Assert.That(FindReason(ofTexts.Owner)).IsEqualTo(StubReason.NoMatchingCallee).Because("the code for texts is somewhere else");
			await Assert.That(FindReason(Game.Unit)).IsEqualTo(StubReason.NoMatchingCallee);
		}

		CalleeResolution Resolve(ManagedType receiver)
		{
			return CreateResolver(methods).Resolve(new CallSite(caller, 0, Address, new RegisterArguments(terms).Set(Register.RCX, terms.Argument(9, receiver))));
		}

		StubReason? FindReason(ManagedType receiver)
		{
			return FindReasonWith(CreateResolver(methods), caller, new RegisterArguments(terms).Set(Register.RCX, terms.Argument(9, receiver)));
		}
	}

	[Test]
	public async Task SharedCodeWithoutAnObjectNeedsAMethodInfo()
	{
		ManagedMethod create = AddStatic("Create", Game.Int32);
		create.Definition.GenericParameters.Add(new AsmResolver.DotNet.GenericParameter("T"));
		ManagedMethod ofObjects = Game.Model.GetManagedMethod(create.Owner, create.Definition, [Game.Model.ObjectType]);
		ManagedMethod ofNumbers = Game.Model.GetManagedMethod(create.Owner, create.Definition, [Game.Int32]);
		methods.Add(Address, ofObjects);
		methods.Add(Address + 0x10, ofNumbers);
		CalleeResolver resolver = CreateResolver(methods);
		arguments.Set(Register.RCX, terms.Argument(2, Game.Int32));

		StubReason? without = FindReason(caller);
		CalleeResolution number = resolver.Resolve(new CallSite(caller, 0, Address + 0x10, arguments));
		arguments.Set(Register.RDX, terms.MethodHandle(ofObjects));

		using (Assert.Multiple())
		{
			await Assert.That(without).IsEqualTo(StubReason.AmbiguousCallee).Because("it could be the instance for any class");
			await Assert.That(number.Method).IsSameReferenceAs(ofNumbers).Because("every value type has code of its own");
			await Assert.That(Resolve(caller).Method).IsSameReferenceAs(ofObjects);
		}
	}

	[Test]
	public async Task EnumsOfOneSizeShareTheirCode()
	{
		ManagedMethod create = AddStatic("Create", Game.Int32);
		create.Definition.GenericParameters.Add(new AsmResolver.DotNet.GenericParameter("T"));
		methods.Add(Address, Game.Model.GetManagedMethod(create.Owner, create.Definition, [Game.FindType("Mode")]));
		arguments.Set(Register.RCX, terms.Argument(2, Game.Int32));

		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee).Because("another enum has the same code");
	}

	/// <summary>
	/// A static method has no object whose type could tell the instances of its class apart.
	/// </summary>
	[Test]
	public async Task AStaticMethodOfASharedInstanceNeedsAMethodInfo()
	{
		TypeDefinition box = Game.FindType("Box`1").Definition!;
		fixture.AddMethod(box, "Create", MethodAttributes.Public | MethodAttributes.Static, null, Game.Int32);
		ManagedMethod ofTexts = GetInstance(box, "Create", Game.Model.StringType);
		ManagedMethod ofNumbers = GetInstance(box, "Create", Game.Int32);
		methods.Add(Address, ofTexts);
		methods.Add(Address + 0x10, ofNumbers);
		arguments.Set(Register.RCX, terms.Argument(2, Game.Int32));

		StubReason? without = FindReason(caller);
		CalleeResolution number = CreateResolver(methods).Resolve(new CallSite(caller, 0, Address + 0x10, arguments));
		arguments.Set(Register.RDX, terms.MethodHandle(ofTexts));

		using (Assert.Multiple())
		{
			await Assert.That(without).IsEqualTo(StubReason.AmbiguousCallee);
			await Assert.That(number.Method).IsSameReferenceAs(ofNumbers);
			await Assert.That(Resolve(caller).Method).IsSameReferenceAs(ofTexts);
		}
	}

	[Test]
	public async Task GenericCodeIsNotResolved()
	{
		methods.Add(Address, Game.FindMethod("Box`1", "Get"));

		await Assert.That(FindReason(caller)).IsEqualTo(StubReason.GenericCode);
	}

	private ManagedMethod GetInstance(TypeDefinition type, string name, ManagedType argument)
	{
		ManagedType owner = Game.Model.GetManagedType(type.MakeGenericInstanceType(false, [argument.Signature]));
		return Game.Model.GetManagedMethod(owner, type.Methods.Single(m => m.Name == name), []);
	}

	private ManagedMethod AddStatic(string name, params ManagedType[] parameters)
	{
		return fixture.AddMethod(tower, name, MethodAttributes.Public | MethodAttributes.Static, null, parameters);
	}

	private ManagedMethod AddConstructor(params ManagedType[] parameters)
	{
		return fixture.AddMethod(tower, ".ctor", MethodAttributes.Public, null, parameters);
	}

	private CalleeResolution Resolve(ManagedMethod from)
	{
		return CreateResolver(methods).Resolve(CreateSite(from, arguments));
	}

	/// <summary>
	/// A call at the start of a method, where a constructor has not called another one yet.
	/// </summary>
	private CallSite CreateSite(ManagedMethod from, RegisterArguments passed)
	{
		return new CallSite(from, 0, Address, passed) { Unconstructed = from.IsInstanceConstructor ? [terms.Argument(0, from.ArgumentTypes[0])] : [] };
	}

	/// <summary>
	/// Why the callee is not certain. If only the fixed order decides between several methods, it is not.
	/// </summary>
	private StubReason? FindReason(ManagedMethod from)
	{
		return FindReasonWith(CreateResolver(methods), from, arguments);
	}

	private StubReason? FindReasonWith(CalleeResolver resolver, ManagedMethod from, RegisterArguments arguments)
	{
		try
		{
			return resolver.Resolve(CreateSite(from, arguments)).Evidence is CalleeEvidence.SameCode ? StubReason.AmbiguousCallee : null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <summary>
	/// Methods of which the test says that they only return a constant.
	/// </summary>
	private sealed class FixedConstants : HashSet<ManagedMethod>, IConstantFunctions
	{
		public bool IsConstant(ManagedMethod method)
		{
			return Contains(method);
		}
	}

	private CalleeResolver CreateResolver(IGameMethods addresses)
	{
		return new CalleeResolver(Game.Model, addresses, new SampleCallingConvention(NativePlatform.Windows), new AccessRules(Game.Model), constants);
	}
}
