using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks the meaning of IL instructions that touch memory, objects or types.
/// </summary>
internal class IlEvaluatorTests
{
	private readonly SampleGame game = new();
	private readonly ProofSamples samples;
	private readonly TermFactory terms = new(EngineLimits.Default);
	private bool isInputOfIl2Cpp;
	private bool knowsZero;

	public IlEvaluatorTests()
	{
		samples = new ProofSamples(game);
	}

	private ManagedType Void => game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Void);

	private Term Unit => terms.Argument(0, game.Unit);

	[Test]
	public async Task AFieldOfAnotherObjectIsLoadedAfterANullCheck()
	{
		ManagedField health = game.FindField("Unit", "health");
		ManagedMethod method = samples.AddMethod("Get", game.Int32, game.Unit);

		await Expect(method, r =>
			{
				r.CheckNotNull(0, Unit);
				return r.Load(terms.FieldAddress(Unit, health), game.Int32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ANarrowFieldIsWidenedWithItsSign()
	{
		ManagedField level = game.FindField("Unit", "level");
		ManagedMethod method = samples.AddMethod("Get", game.Int32, game.Unit);

		await Expect(method, r =>
			{
				r.CheckNotNull(0, Unit);
				return terms.SignExtend(r.Load(terms.FieldAddress(Unit, level), level.Type), 32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, level.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AStaticFieldInitializesItsClassFirst()
	{
		ManagedField size = game.FindField("Registry", "size");
		ManagedMethod method = samples.AddMethod("Get", game.Int32);

		await Expect(method, r =>
			{
				r.InitializeClass(0, game.Registry);
				return r.Load(terms.FieldAddress(null, size), game.Int32);
			},
			new(CilOpCodes.Ldsfld, size.Definition), new(CilOpCodes.Ret));
	}

	/// <summary>
	/// IL2CPP writes a C function there, and still initializes the class of the method.
	/// </summary>
	[Test]
	public async Task AMethodThatStandsForACFunctionIsAnOperation()
	{
		ManagedType real = game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.Double);
		ManagedMethod method = samples.AddMethod("Compute", real, real);
		game.AddNumberMethods();
		ManagedMethod sine = game.Model.NumberMethods.FindAll(NumberFunction.Sine, 64)[0];

		await Expect(method, r =>
			{
				r.InitializeClass(0, sine.Owner);
				return terms.FloatFunction(NumberFunction.Sine, terms.Argument(0, real));
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, sine.Definition), new(CilOpCodes.Ret));
	}

	/// <summary>
	/// The processor converts to signed numbers of 32 and 64 bits, and the others are parts of these.
	/// </summary>
	[Test]
	public async Task NumbersAreConvertedToNarrowAndUnsignedIntegers()
	{
		ManagedType real = game.Single;
		Term argument = terms.Argument(0, real);
		(CilOpCode OpCode, Term Expected)[] conversions =
		[
			(CilOpCodes.Conv_U4, terms.Truncate(terms.ConvertFloatToSigned(argument, 64), 32)),
			(CilOpCodes.Conv_I1, terms.SignExtend(terms.Truncate(terms.ConvertFloatToSigned(argument, 32), 8), 32)),
			(CilOpCodes.Conv_U1, terms.ZeroExtend(terms.Truncate(terms.ConvertFloatToSigned(argument, 32), 8), 32)),
			(CilOpCodes.Conv_I2, terms.SignExtend(terms.Truncate(terms.ConvertFloatToSigned(argument, 32), 16), 32)),
			(CilOpCodes.Conv_U2, terms.ZeroExtend(terms.Truncate(terms.ConvertFloatToSigned(argument, 32), 16), 32)),
		];
		foreach ((CilOpCode opCode, Term expected) in conversions)
		{
			await Expect(samples.AddMethod($"Convert{opCode.Mnemonic}", game.Int32, real), _ => expected, new(CilOpCodes.Ldarg_0), new(opCode), new(CilOpCodes.Ret));
		}
	}

	[Test]
	public async Task AStaticCallInitializesTheClassAfterItsArguments()
	{
		ManagedMethod register = game.FindMethod("Registry", "Register");
		ManagedMethod create = samples.Recruit().Method;
		ManagedMethod method = samples.AddMethod("Enroll", Void);

		await Expect(method, r =>
			{
				Term unit = r.Call(0, create, [terms.Constant(1, 32)])!;
				r.InitializeClass(0, game.Registry);
				return r.Call(0, register, [unit]);
			},
			new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Call, create.Definition), new(CilOpCodes.Call, register.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AStaticConstructorDoesNotInitializeItsOwnClass()
	{
		ManagedMethod staticConstructor = game.FindMethod("Registry", ".cctor");
		ManagedField size = game.FindField("Registry", "size");
		game.Registry.Definition!.IsBeforeFieldInit = true;

		using (Assert.Multiple())
		{
			await Assert.That(EmissionRules.GetInitializedClass(staticConstructor, size)).IsNull();
			await Assert.That(EmissionRules.GetInitializedClass(game.FindMethod("Registry", "Register"), size)).IsSameReferenceAs(game.Registry);
		}
	}

	[Test]
	public async Task OnlySomeCallsInitializeTheClass()
	{
		AddStaticConstructor(game.Unit);
		AddStaticConstructor(game.Point);
		ManagedMethod caller = samples.AddMethod("Caller", Void);

		using (Assert.Multiple())
		{
			await Assert.That(EmissionRules.GetInitializedClass(caller, game.FindMethod("Unit", "GetCount"))).IsSameReferenceAs(game.Unit).Because("it is static");
			await Assert.That(EmissionRules.GetInitializedClass(caller, game.FindMethod("Unit", ".ctor"))).IsSameReferenceAs(game.Unit).Because("a derived class calls it");
			await Assert.That(EmissionRules.GetInitializedClass(caller, game.FindMethod("Point", "GetX"))).IsSameReferenceAs(game.Point).Because("a structure needs no constructor");
			await Assert.That(EmissionRules.GetInitializedClass(caller, game.FindMethod("Unit", "GetHealth"))).IsNull().Because("there is an object already");
			await Assert.That(EmissionRules.GetInitializedClass(caller, game.FindMethod("Entity", ".ctor"))).IsNull().Because("it has no static constructor");
		}
	}

	[Test]
	public async Task ATypeThatUnityInitializesAtTheStartNeedsNoCheck()
	{
		TypeDefinition attribute = new("Unity.IL2CPP.CompilerServices", "Il2CppEagerStaticClassConstructionAttribute", TypeAttributes.Public);
		MethodDefinition constructor = new(".ctor", MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName, MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void));
		attribute.Methods.Add(constructor);
		game.Scripts.TopLevelTypes.Add(attribute);
		game.Registry.Definition!.CustomAttributes.Add(new CustomAttribute(constructor));
		ManagedField size = game.FindField("Registry", "size");
		AddStaticConstructor(game.Unit);
		ManagedMethod staticConstructor = game.FindMethod("Unit", ".cctor");

		using (Assert.Multiple())
		{
			await Assert.That(EmissionRules.GetInitializedClass(samples.AddMethod("Caller", Void), size)).IsNull();
			await Assert.That(EmissionRules.GetInitializedClass(staticConstructor, size)).IsNull();
			game.Unit.Definition!.CustomAttributes.Add(new CustomAttribute(constructor));
			await Assert.That(EmissionRules.GetInitializedClass(staticConstructor, size)).IsSameReferenceAs(game.Registry).Because("both run at the start, in an unknown order");
		}
	}

	[Test]
	public async Task AVirtualCallThatNothingCanOverrideIsDirect()
	{
		ManagedMethod tick = game.FindMethod("Unit", "Tick");
		ManagedMethod method = samples.AddMethod("Step", Void, game.Unit);
		game.Unit.Definition!.IsSealed = true;

		await Expect(method, r =>
			{
				r.CheckNotNull(0, Unit);
				return r.Call(0, tick, [Unit]);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Callvirt, tick.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AVolatileFieldHasABarrierOnTheRightSide()
	{
		ManagedField health = game.FindField("Unit", "health");
		ManagedMethod method = samples.AddMethod("Increase", Void, game.Unit);

		await Expect(method, r =>
			{
				Term address = terms.FieldAddress(Unit, health);
				r.CheckNotNull(0, Unit);
				Term value = r.Load(address, game.Int32);
				r.MemoryBarrier(0);
				r.MemoryBarrier(0);
				r.Store(0, address, game.Int32, terms.Add(value, terms.Constant(1, 32)));
				return null;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Volatile), new(CilOpCodes.Ldfld, health.Definition), new(CilOpCodes.Ldc_I4_1), new(CilOpCodes.Add),
			new(CilOpCodes.Volatile), new(CilOpCodes.Stfld, health.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AnArrayElementIsCheckedForNullAndForItsIndex()
	{
		ManagedType array = game.Model.GetArrayType(game.Byte);
		ManagedMethod method = samples.AddMethod("Get", game.Int32, array, game.Int32);

		await Expect(method, r =>
			{
				Term elements = terms.Argument(0, array);
				Term index = terms.Argument(1, game.Int32);
				r.CheckNotNull(0, elements);
				r.ThrowIf(0, terms.Not(terms.Less(false, index, terms.ArrayLength(elements))), RuntimeException.IndexOutOfRange);
				return terms.ZeroExtend(r.Load(terms.ElementAddress(elements, index, game.Byte), game.Byte), 32);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldelem_U1), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ANewArrayIsFilledAndMeasured()
	{
		ManagedType array = game.Model.GetArrayType(game.Int32);
		ManagedMethod method = samples.AddMethod("Create", game.Int32, game.Int32);

		await Expect(method, r =>
			{
				Term elements = r.AllocateArray(0, array, terms.Argument(0, game.Int32));
				r.ThrowIf(0, terms.Not(terms.Less(false, terms.Constant(2, 32), terms.ArrayLength(elements))), RuntimeException.IndexOutOfRange);
				r.Store(0, terms.ElementAddress(elements, terms.Constant(2, 32), game.Int32), game.Int32, terms.Constant(7, 32));
				return terms.ArrayLength(elements);
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Newarr, game.Int32.Definition), new(CilOpCodes.Dup), new(CilOpCodes.Ldc_I4_2), new(CilOpCodes.Ldc_I4_7), new(CilOpCodes.Stelem_I4),
			new(CilOpCodes.Ldlen), new(CilOpCodes.Conv_I4), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ACastFailsForAnObjectOfAnotherTypeOnly()
	{
		ManagedType entity = game.FindType("Entity");
		ManagedMethod method = samples.AddMethod("Cast", game.Unit, entity);

		await Expect(method, r =>
			{
				Term value = terms.Argument(0, entity);
				r.ThrowIf(0, terms.And(terms.Not(terms.IsZero(value)), terms.Not(terms.IsInstance(value, game.Unit))), RuntimeException.InvalidCast);
				return value;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Castclass, game.Unit.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ATypeTestGivesTheObjectOrNull()
	{
		ManagedType entity = game.FindType("Entity");
		ManagedMethod method = samples.AddMethod("IsUnit", game.Boolean, entity);

		await Expect(method, r => terms.ZeroExtend(terms.Not(terms.IsZero(terms.IfThenElse(terms.IsInstance(terms.Argument(0, entity), game.Unit), terms.Argument(0, entity), terms.Null()))), 8),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Isinst, game.Unit.Definition), new(CilOpCodes.Ldnull), new(CilOpCodes.Cgt_Un), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task ABoxedNumberIsAnObject()
	{
		ManagedMethod method = samples.AddMethod("Box", game.Model.ObjectType, game.Int32);

		await Expect(method, r => r.Box(0, game.Int32, terms.Argument(0, game.Int32), game.Model.ObjectType),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Box, game.Int32.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AStructureIsLoadedAndStoredByItsLeaves()
	{
		ManagedField position = game.FindField("Unit", "position");
		ManagedField x = game.FindField("Point", "X");
		ManagedField y = game.FindField("Point", "Y");
		ManagedMethod method = samples.AddMethod("Follow", game.Int32, game.Unit, game.Unit);

		await Expect(method, r =>
			{
				Term from = terms.FieldAddress(terms.Argument(1, game.Unit), position);
				Term to = terms.FieldAddress(Unit, position);
				r.CheckNotNull(0, terms.Argument(1, game.Unit));
				Term first = r.Load(terms.FieldAddress(from, x), game.Int32);
				Term second = r.Load(terms.FieldAddress(from, y), game.Int32);
				r.CheckNotNull(0, Unit);
				r.Store(0, terms.FieldAddress(to, x), game.Int32, first);
				r.Store(0, terms.FieldAddress(to, y), game.Int32, second);
				return second;
			},
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldfld, position.Definition), new(CilOpCodes.Stfld, position.Definition),
			new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldflda, position.Definition), new(CilOpCodes.Ldfld, y.Definition), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task AValueBehindAReferenceIsReadAndWritten()
	{
		ManagedMethod addTo = game.FindMethod("Unit", "AddTo");
		Term total = terms.Argument(1, game.Model.GetByReferenceType(game.Int32));

		await Expect(addTo, r =>
			{
				r.Store(0, total, game.Int32, terms.Add(r.Load(total, game.Int32), terms.Constant(3, 32)));
				return null;
			},
			new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldind_I4), new(CilOpCodes.Ldc_I4_3), new(CilOpCodes.Add), new(CilOpCodes.Stind_I4), new(CilOpCodes.Ret));
	}

	[Test]
	public async Task OnlyAClassThatIsNotAbstractIsCreated()
	{
		ManagedMethod method = samples.AddMethod("Create", game.Unit);
		MethodDefinition constructor = game.FindMethod("Unit", ".ctor").Definition;

		using (Assert.Multiple())
		{
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Newobj, game.FindMethod("Unit", "Tick").Definition), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Newobj, AddConstructor(game.Point)), new(CilOpCodes.Pop), new(CilOpCodes.Ldnull), new(CilOpCodes.Ret));
			game.Unit.Definition!.IsAbstract = true;
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Newobj, constructor), new(CilOpCodes.Ret));
		}

		MethodDefinition AddConstructor(ManagedType type)
		{
			MethodDefinition result = new(".ctor", constructor.Attributes, MethodSignature.CreateInstance(game.Scripts.CorLibTypeFactory.Void));
			type.Definition!.Methods.Add(result);
			return result;
		}
	}

	[Test]
	public async Task ALocationIsOnlyAccessedAsItsOwnType()
	{
		ManagedType numbers = game.Model.GetArrayType(game.Byte);
		ManagedType reference = game.Model.GetByReferenceType(game.Byte);
		ManagedMethod method = samples.AddMethod("Reinterpret", Void, numbers, reference);

		using (Assert.Multiple())
		{
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ldelem_I1), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ldelem_U2), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldind_I1), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldobj, game.Int32.Definition), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Stind_I2), new(CilOpCodes.Ret));
		}
	}

	/// <summary>
	/// IL2CPP checks the object of a <c>call</c>, although IL does not.
	/// </summary>
	[Test]
	public async Task OnlyIl2CppChecksTheObjectOfADirectCall()
	{
		ManagedMethod getHealth = game.FindMethod("Unit", "GetHealth");
		ManagedMethod method = samples.AddMethod("GetOther", game.Int32, game.Unit);
		ImmutableArray<CilInstruction> code = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, getHealth.Definition), new(CilOpCodes.Ret)];

		EffectRecorder generated = Evaluate(method, code).Recorder;
		isInputOfIl2Cpp = true;
		EffectRecorder original = Evaluate(method, code).Recorder;
		EffectRecorder onItself = Evaluate(getHealth, code).Recorder;

		using (Assert.Multiple())
		{
			await Assert.That(generated.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Call])).IsTrue();
			await Assert.That(original.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.NullCheck, EffectKind.Call])).IsTrue();
			await Assert.That(onItself.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Call])).IsTrue();
		}
	}

	/// <summary>
	/// Older versions of IL2CPP load the field, so a proof has to look at it like at any other.
	/// </summary>
	[Test]
	public async Task TheZeroOfNativeIntegersIsAConstantOnlyIfAsked()
	{
		ManagedType nativeInteger = game.Model.GetManagedType(game.Scripts.CorLibTypeFactory.IntPtr);
		FieldDefinition zero = new("Zero", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, new FieldSignature(nativeInteger.Signature));
		FieldDefinition other = new("One", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, new FieldSignature(nativeInteger.Signature));
		nativeInteger.Definition!.Fields.Add(zero);
		nativeInteger.Definition.Fields.Add(other);

		using (Assert.Multiple())
		{
			await Expect(samples.AddMethod("LoadZero", nativeInteger), r => r.Load(terms.FieldAddress(null, game.Model.GetManagedField(zero)), nativeInteger),
				new(CilOpCodes.Ldsfld, zero), new(CilOpCodes.Ret));
			knowsZero = true;
			await Expect(samples.AddMethod("GetZero", nativeInteger), r => terms.Constant(0, 64), new(CilOpCodes.Ldsfld, zero), new(CilOpCodes.Ret));
			await Expect(samples.AddMethod("GetOne", nativeInteger), r => r.Load(terms.FieldAddress(null, game.Model.GetManagedField(other)), nativeInteger),
				new(CilOpCodes.Ldsfld, other), new(CilOpCodes.Ret));
		}
	}

	[Test]
	public async Task AThrownObjectIsCheckedForNull()
	{
		ManagedMethod method = samples.AddMethod("Fail", Void, game.Unit);
		EffectRecorder expected = CreateRecorder(method);
		expected.CheckNotNull(0, Unit);

		(EffectRecorder recorder, IlExit exit) = Evaluate(method, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Throw));

		using (Assert.Multiple())
		{
			await Assert.That(exit.Kind).IsEqualTo(IlExitKind.Throw);
			await Assert.That(exit.Value).IsSameReferenceAs(Unit);
			await Assert.That(recorder.Effects.Single().IsSameAs(expected.Effects.Single())).IsTrue();
		}
	}

	[Test]
	public async Task WhatNeedsAnUnknownFactIsNotEvaluated()
	{
		ManagedType units = game.Model.GetArrayType(game.Unit);
		ManagedMethod method = samples.AddMethod("Unknown", Void, units, game.Unit);
		ManagedMethod point = game.FindMethod("Point", "GetX");

		using (Assert.Multiple())
		{
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldc_I4_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stelem_Ref), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldtoken, point.Definition), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.KnownInstructions, method, new(CilOpCodes.Ldstr, "a"), new(CilOpCodes.Unbox_Any, game.Int32.Definition), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Volatile), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, point.Definition), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Ldarg_S, (byte)9), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.DefinedValues, method, new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Clt_Un), new(CilOpCodes.Pop), new(CilOpCodes.Ret));
		}
	}

	/// <summary>
	/// A pointer to a local or argument that nobody else sees is only another way to use it.
	/// </summary>
	[Test]
	public async Task AnArgumentCanBeChangedThroughItsAddress()
	{
		ManagedType spot = game.FindType("Spot");
		ManagedMethod method = samples.AddMethod("Change", spot, spot, game.Int32);
		ManagedField place = game.FindField("Spot", "place");
		ManagedField x = game.FindField("Point", "X");
		ManagedField y = game.FindField("Point", "Y");

		using (Assert.Multiple())
		{
			// spot.place.Y = number; return spot;
			await Expect(method, r => terms.Aggregate(spot, [Member(0, game.Int32), terms.Argument(1, game.Int32), Member(2, game.Single), Member(3, game.Unit)]),
				new(CilOpCodes.Ldarga_S, (byte)0), new(CilOpCodes.Ldflda, place.Definition), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, y.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret));
			// spot.place = default(Point); return spot;
			await Expect(method, r => terms.Aggregate(spot, [terms.Constant(0, 32), terms.Constant(0, 32), Member(2, game.Single), Member(3, game.Unit)]),
				new(CilOpCodes.Ldarga_S, (byte)0), new(CilOpCodes.Ldflda, place.Definition), new(CilOpCodes.Initobj, game.Point.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret));
			// The value on the stack was read before.
			await Expect(method, r => terms.Argument(0, spot),
				new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldarga_S, (byte)0), new(CilOpCodes.Initobj, spot.Definition), new(CilOpCodes.Ret));
			// *&number = 5, and spot.place.X read through the address
			await Expect(samples.AddMethod("Read", game.Int32, spot, game.Int32), r => terms.Subtract(terms.Constant(5, 32), Member(0, game.Int32)),
				new(CilOpCodes.Ldarga_S, (byte)1), new(CilOpCodes.Ldc_I4_5), new(CilOpCodes.Stind_I4), new(CilOpCodes.Ldarga_S, (byte)1), new(CilOpCodes.Ldind_I4),
				new(CilOpCodes.Ldarga_S, (byte)0), new(CilOpCodes.Ldflda, place.Definition), new(CilOpCodes.Ldfld, x.Definition), new(CilOpCodes.Sub), new(CilOpCodes.Ret));
			await Refuse(ProofObligation.ValidBody, method, new(CilOpCodes.Ldarga_S, (byte)0), new(CilOpCodes.Ldarg_1), new(CilOpCodes.Stfld, x.Definition), new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ret));
		}

		Term Member(int index, ManagedType type)
		{
			return terms.Member(terms.Argument(0, spot), index, type);
		}
	}

	private async Task Expect(ManagedMethod method, Func<EffectRecorder, Term?> describe, params ImmutableArray<CilInstruction> code)
	{
		EffectRecorder expected = CreateRecorder(method);
		Term? value = describe(expected);

		(EffectRecorder actual, IlExit exit) = Evaluate(method, code);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join("\n", actual.Effects)).IsEqualTo(string.Join("\n", expected.Effects));
			await Assert.That(actual.Effects.Count == expected.Effects.Count && actual.Effects.Zip(expected.Effects).All(p => p.First.IsSameAs(p.Second))).IsTrue();
			await Assert.That(exit.Kind).IsEqualTo(IlExitKind.Return);
			await Assert.That(exit.Value).IsSameReferenceAs(value);
		}
	}

	private async Task Refuse(ProofObligation obligation, ManagedMethod method, params ImmutableArray<CilInstruction> code)
	{
		IlEvaluationException? exception = await Assert.That(() => { Evaluate(method, code); }).Throws<IlEvaluationException>();
		await Assert.That(exception!.Obligation).IsEqualTo(obligation).Because(exception.Message);
	}

	private (EffectRecorder Recorder, IlExit Exit) Evaluate(ManagedMethod method, params ImmutableArray<CilInstruction> code)
	{
		EffectRecorder recorder = CreateRecorder(method);
		IlContext context = new(game.Model, new ModelMembers(game.Model), new SampleTypeLayout(game.Model), terms, recorder, knowsZero);
		CilMethodBody body = ProofSample.CreateBody(code, []);
		IlPaths paths = new(terms);
		paths.MoveNext();
		ImmutableArray<IlSlot> arguments = [.. method.ArgumentTypes.Select((t, i) => new IlSlot(t, IlConversions.FromLocation(terms, terms.Argument(i, t), t)))];
		IlState state = new(method, new IlCode(body), 0, arguments, [], isInputOfIl2Cpp);
		return (recorder, new IlEvaluator(context, paths, new HashSet<int>()).Run(state, new HashSet<int>()));
	}

	private EffectRecorder CreateRecorder(ManagedMethod method)
	{
		return new EffectRecorder(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
	}

	private void AddStaticConstructor(ManagedType type)
	{
		MethodAttributes attributes = MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName;
		type.Definition!.Methods.Add(new MethodDefinition(".cctor", attributes, MethodSignature.CreateStatic(game.Scripts.CorLibTypeFactory.Void)));
	}
}
