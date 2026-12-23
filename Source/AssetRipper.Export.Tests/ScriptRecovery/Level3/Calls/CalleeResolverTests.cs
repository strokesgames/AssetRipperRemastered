using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

internal class CalleeResolverTests
{
	private const ulong Address = 0x1000;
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
			await Assert.That(Find([Game.FindMethod("Registry", "Register"), takesText], terms.Null())).IsEqualTo(StubReason.AmbiguousCallee).Because("null has every type");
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

	[Test]
	public async Task AConstructorWithUnknownArgumentsLeavesTheCallOpen()
	{
		ManagedMethod constructor = Game.FindMethod("Unit", ".ctor");
		ManagedMethod other = fixture.AddMethod(Game.Unit.Definition!, ".ctor", MethodAttributes.Public, null, Game.Point);
		Term unit = terms.Result(0, 0, Game.Unit);
		methods.Add(Address, constructor, other);
		arguments.Set(Register.RCX, unit);
		CallSite site = new(caller, 0, Address, arguments) { Unconstructed = [unit] };

		StubException? exception = null;
		try
		{
			CreateResolver(methods).Resolve(site);
		}
		catch (StubException thrown)
		{
			exception = thrown;
		}

		await Assert.That(exception?.Reason).IsEqualTo(StubReason.AmbiguousCallee);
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
			await Assert.That(FindReason(caller)).IsEqualTo(StubReason.AmbiguousCallee).Because("another method of the class has no such call");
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

	private StubReason? FindReason(ManagedMethod from)
	{
		return FindReasonWith(CreateResolver(methods), from, arguments);
	}

	private StubReason? FindReasonWith(CalleeResolver resolver, ManagedMethod from, RegisterArguments arguments)
	{
		try
		{
			resolver.Resolve(CreateSite(from, arguments));
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private CalleeResolver CreateResolver(IGameMethods addresses)
	{
		return new CalleeResolver(Game.Model, addresses, new SampleCallingConvention(NativePlatform.Windows), new AccessRules(Game.Model));
	}
}
