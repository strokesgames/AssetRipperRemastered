using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// The source code of generic classes, made from the code that all reference types share, and its comparison with the code of other types.
/// </summary>
internal class GenericStatementTests
{
	private readonly EmissionFixture fixture = new();
	private readonly TypeDefinition box;

	private SampleGame Game => fixture.Game;

	private ManagedType Shared => Game.Model.GetSharedReference(box.GenericParameters[0]);

	private ManagedType SharedBox => Game.Model.GetInstance(box, [Shared]);

	private ManagedType Elements => Game.Model.GetArrayType(Shared);

	private ManagedType ObjectType => Game.Model.ObjectType;

	public GenericStatementTests()
	{
		box = Game.FindType("Box`1").Definition!;
	}

	[Test]
	public async Task TheDefaultValueNeedsNoClass()
	{
		string source = Print(Shared, [], (t, r) => t.Null());

		await Assert.That(source).IsEqualTo("return default;");
	}

	[Test]
	public async Task AParameterForClassesHasNull()
	{
		box.GenericParameters[0].Attributes |= GenericParameterAttributes.ReferenceTypeConstraint;

		await Assert.That(Print(Shared, [], (t, r) => t.Null())).IsEqualTo("return null;");
	}

	[Test]
	public async Task ElementsAreReadAndWritten()
	{
		string source = Print(Shared, [Elements, Shared], (t, r) =>
		{
			Term address = t.ElementAddress(t.Argument(1, Elements), t.Constant(1, 32), Shared);
			r.CheckNotNull(0, t.Argument(1, Elements));
			r.CheckIndex(0, t.Argument(1, Elements), t.Constant(1, 32));
			Term old = r.Load(address, Shared);
			r.Store(0, address, Shared, t.Argument(2, Shared));
			return old;
		});

		await Assert.That(source).IsEqualTo("T result = P_0[1];\nP_0[1] = P_1;\nreturn result;");
	}

	[Test]
	public async Task LocationsBehindReferencesAreReadAndWritten()
	{
		ManagedType reference = Game.Model.GetByReferenceType(Shared);
		string source = Print(null, [reference, reference], (t, r) =>
		{
			r.Store(0, t.Argument(1, reference), Shared, r.Load(t.Argument(2, reference), Shared));
			return null;
		});

		await Assert.That(source).IsEqualTo("P_0 = P_1;");
	}

	[Test]
	public async Task AnObjectIsCastToTheType()
	{
		string source = Print(Shared, [ObjectType], (t, r) =>
		{
			r.CheckCast(0, t.Argument(1, ObjectType), Shared);
			return t.Argument(1, ObjectType);
		});

		await Assert.That(source).IsEqualTo("return (T)P_0;");
	}

	[Test]
	public async Task AnObjectIsTestedForTheType()
	{
		string source = Print(Game.Boolean, [ObjectType], (t, r) => t.ZeroExtend(t.IsInstance(t.Argument(1, ObjectType), Shared), 8));

		await Assert.That(source).IsEqualTo("return P_0 is T;");
	}

	[Test]
	public async Task AValueIsAnObjectWhereOneIsNeeded()
	{
		string source = Print(ObjectType, [], (t, r) => r.Load(t.FieldAddress(t.Argument(0, SharedBox), Value(SharedBox)), Shared));

		await Assert.That(source).IsEqualTo("return value;");
	}

	/// <summary>
	/// The source calls a method of an interface on the value itself, in whatever place that is.
	/// </summary>
	[Test]
	public async Task AMethodIsCalledOnTheValue()
	{
		ManagedMethod getNumber = AddNumbered();
		string ofArgument = Print(Game.Int32, [Shared], (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, Shared));
			return r.VirtualCall(0, getNumber, [t.Argument(1, Shared)]);
		});
		string ofField = Print(Game.Int32, [], (t, r) =>
		{
			Term value = r.Load(t.FieldAddress(t.Argument(0, SharedBox), Value(SharedBox)), Shared);
			r.CheckNotNull(0, value);
			return r.VirtualCall(0, getNumber, [value]);
		});

		using (Assert.Multiple())
		{
			await Assert.That(ofArgument).IsEqualTo("return P_0.GetNumber();");
			await Assert.That(ofField).IsEqualTo("return value.GetNumber();");
		}
	}

	/// <summary>
	/// For a reference it makes no difference whether the method is called on the field or on a copy of it. A structure could change itself, so the
	/// source only has a copy if the field can have another value when the call is made.
	/// </summary>
	[Test]
	public async Task AFieldIsOnlyCopiedForACallIfItHasTo()
	{
		ManagedMethod getNumber = AddNumbered();
		ManagedMethod tick = Game.FindMethod("Unit", "Tick");
		string ofElement = Print(Game.Int32, [Elements], (t, r) =>
		{
			Term array = t.Argument(1, Elements);
			r.CheckNotNull(0, array);
			r.CheckIndex(0, array, t.Constant(1, 32));
			Term value = r.Load(t.ElementAddress(array, t.Constant(1, 32), Shared), Shared);
			r.CheckNotNull(0, value);
			return r.VirtualCall(0, getNumber, [value]);
		});
		string ofOldValue = Print(Game.Int32, [Game.Unit], (t, r) =>
		{
			Term value = r.Load(t.FieldAddress(t.Argument(0, SharedBox), Value(SharedBox)), Shared);
			r.CheckNotNull(0, t.Argument(1, Game.Unit));
			r.VirtualCall(0, tick, [t.Argument(1, Game.Unit)]);
			r.CheckNotNull(0, value);
			return r.VirtualCall(0, getNumber, [value]);
		});
		Value(SharedBox).Definition.IsInitOnly = true;
		string ofReadOnly = Print(Game.Int32, [], (t, r) =>
		{
			Term value = r.Load(t.FieldAddress(t.Argument(0, SharedBox), Value(SharedBox)), Shared);
			r.CheckNotNull(0, value);
			return r.VirtualCall(0, getNumber, [value]);
		});

		using (Assert.Multiple())
		{
			await Assert.That(ofElement).IsEqualTo("return P_0[1].GetNumber();");
			await Assert.That(ofOldValue).IsEqualTo("T val = value;\nP_0.Tick();\nreturn val.GetNumber();");
			await Assert.That(ofReadOnly).IsEqualTo("return value.GetNumber();").Because("C# makes the copy of a field that nobody can change by itself");
		}
	}

	/// <summary>
	/// A value type calls its own method, whose code is mostly a part of the caller, and there is no box.
	/// </summary>
	[Test]
	public async Task AValueTypeCallsItsOwnMethod()
	{
		ManagedMethod getNumber = AddNumbered();
		TypeDefinition definition = Game.Scripts.AddStructure("Ticket", Game.Int32.Signature);
		definition.Interfaces.Add(new InterfaceImplementation(getNumber.Definition.DeclaringType!));
		ManagedType ticket = Game.Model.GetManagedType(definition);
		ManagedType reference = Game.Model.GetByReferenceType(ticket);
		fixture.Define(ticket, "GetNumber", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot | MethodAttributes.Final, Game.Int32, [], (t, r) => r.Load(t.FieldAddress(t.Argument(0, reference), Number()), Game.Int32));
		ManagedMethod method = fixture.AddMethod(box, "Rank", MethodAttributes.Public, Game.Int32, Shared);
		LiftedMethod shared = Lift(method, Shared, (t, r) =>
		{
			r.CheckNotNull(0, t.Argument(1, Shared));
			return r.VirtualCall(0, getNumber, [t.Argument(1, Shared)]);
		});
		GeneratedBody body = fixture.Generate(shared);

		using (Assert.Multiple())
		{
			await Assert.That(fixture.Check(shared, body).IsAccepted).IsTrue();
			await Assert.That(CheckInstance(Lift(method, ticket, (t, r) => t.Member(t.Argument(1, ticket), 0, Game.Int32)), shared, body)).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckInstance(Lift(method, ticket, (t, r) => t.Constant(5, 32)), shared, body)).IsNotEqualTo(ProofObligation.None).Because("it returns another number");
			await Assert.That(CheckInstance(Lift(method, ticket, (t, r) =>
			{
				r.Box(0, ticket, t.Argument(1, ticket), ObjectType);
				return t.Member(t.Argument(1, ticket), 0, Game.Int32);
			}), shared, body)).IsNotEqualTo(ProofObligation.None).Because("nobody creates a box");
		}

		ManagedField Number()
		{
			return Game.Model.GetManagedField(ticket, definition.Fields[0]);
		}
	}

	[Test]
	public async Task OnlyThePrefixMakesAnObjectOfAValue()
	{
		ManagedMethod getNumber = AddNumbered();
		TypeSpecification operand = new(new GenericParameterSignature(GenericParameterType.Type, 0));
		IMethodDescriptor method = getNumber.Definition;

		using (Assert.Multiple())
		{
			await Assert.That(Check(new(CilOpCodes.Ldarga_S), new(CilOpCodes.Constrained, operand), new(CilOpCodes.Callvirt, method))).IsEqualTo(ProofObligation.None);
			await Assert.That(Check(new(CilOpCodes.Ldarg_1), new(CilOpCodes.Box, operand), new(CilOpCodes.Callvirt, method))).IsEqualTo(ProofObligation.None);
			await Assert.That(Check(new(CilOpCodes.Ldarg_1), new(CilOpCodes.Callvirt, method))).IsEqualTo(ProofObligation.ValidBody).Because("the value is no object");
			await Assert.That(Check(new(CilOpCodes.Ldarg_1), new(CilOpCodes.Constrained, operand), new(CilOpCodes.Callvirt, method))).IsEqualTo(ProofObligation.ValidBody).Because("the prefix needs an address");
			await Assert.That(Check(new(CilOpCodes.Ldarga_S), new(CilOpCodes.Callvirt, method))).IsEqualTo(ProofObligation.ValidBody).Because("an address is no object");
			await Assert.That(Check(new(CilOpCodes.Ldarga_S), new(CilOpCodes.Constrained, Game.Unit.Definition!), new(CilOpCodes.Callvirt, method))).IsNotEqualTo(ProofObligation.None).Because("it is another type");
		}

		ProofObligation Check(params CilInstruction[] instructions)
		{
			ManagedMethod caller = fixture.AddMethod(box, "Rank", MethodAttributes.Public, Game.Int32, Shared);
			CilMethodBody body = new();
			body.Instructions.AddRange(instructions.Select(i => i.OpCode == CilOpCodes.Ldarga_S ? new CilInstruction(i.OpCode, caller.Definition.Parameters[0]) : i));
			body.Instructions.Add(CilOpCodes.Ret);
			LiftedMethod lifted = Lift(caller, Shared, (t, r) =>
			{
				r.CheckNotNull(0, t.Argument(1, Shared));
				return r.VirtualCall(0, getNumber, [t.Argument(1, Shared)]);
			});
			return fixture.Check(lifted, new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], []))).Obligation;
		}
	}

	/// <summary>
	/// <c>interface INumbered { int GetNumber(); }</c>, which the generic class wants from its parameter.
	/// </summary>
	private ManagedMethod AddNumbered()
	{
		TypeDefinition numbered = Game.Scripts.AddInterface("INumbered");
		MethodDefinition getNumber = numbered.AddMethod("GetNumber", MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot | MethodAttributes.Abstract, Game.Int32.Signature);
		box.GenericParameters[0].Constraints.Add(new GenericParameterConstraint(numbered));
		return Game.Model.GetManagedMethod(getNumber);
	}

	/// <summary>
	/// IL2CPP leaves out the box of a value that is only compared with null, and so must whoever compares the two.
	/// </summary>
	[Test]
	public async Task TheCodeForAnotherTypeBehavesTheSame()
	{
		ManagedMethod method = fixture.AddMethod(box, "IsNull", MethodAttributes.Public, Game.Boolean);
		LiftedMethod shared = Lift(method, Shared, (t, r) => t.ZeroExtend(t.IsZero(r.Load(t.FieldAddress(t.Argument(0, SharedBox), Value(SharedBox)), Shared)), 8));
		GeneratedBody body = fixture.Generate(shared);

		using (Assert.Multiple())
		{
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) => t.Constant(0, 8)), shared, body)).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) => t.Constant(1, 8)), shared, body)).IsEqualTo(ProofObligation.SameResult).Because("a number is never null");
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) =>
			{
				r.Box(0, Game.Int32, r.Load(t.FieldAddress(t.Argument(0, Game.Model.GetInstance(box, [Game.Int32])), Value(Game.Model.GetInstance(box, [Game.Int32]))), Game.Int32), ObjectType);
				return t.Constant(0, 8);
			}), shared, body)).IsEqualTo(ProofObligation.SameEffects).Because("nobody creates a box");
		}
	}

	[Test]
	public async Task EveryDifferenceInTheCodeForAnotherTypeCounts()
	{
		ManagedMethod method = fixture.AddMethod(box, "Exchange", MethodAttributes.Public, Shared, Shared);
		LiftedMethod shared = Lift(method, Shared, Exchange(SharedBox, Shared));
		GeneratedBody body = fixture.Generate(shared);
		ManagedType numbers = Game.Model.GetInstance(box, [Game.Int32]);

		using (Assert.Multiple())
		{
			await Assert.That(CheckInstance(Lift(method, Game.Int32, Exchange(numbers, Game.Int32)), shared, body)).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) => r.Load(t.FieldAddress(t.Argument(0, numbers), Value(numbers)), Game.Int32)), shared, body))
				.IsNotEqualTo(ProofObligation.None).Because("it stores nothing");
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) =>
			{
				Exchange(numbers, Game.Int32)(t, r);
				return t.Argument(1, Game.Int32);
			}), shared, body)).IsNotEqualTo(ProofObligation.None).Because("it returns the new value");
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) =>
			{
				Term old = Exchange(numbers, Game.Int32)(t, r)!;
				r.Call(0, Game.FindMethod("Battle", "Clear"), [t.Constant(0, 8)]);
				return old;
			}), shared, body)).IsNotEqualTo(ProofObligation.None).Because("it calls something");
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) =>
			{
				Term address = t.FieldAddress(t.Argument(0, numbers), Value(numbers));
				Term old = r.Load(address, Game.Int32);
				r.Store(0, address, Game.Int32, t.Add(t.Argument(1, Game.Int32), t.Constant(1, 32)));
				return old;
			}), shared, body)).IsNotEqualTo(ProofObligation.None).Because("it stores another value");
		}
	}

	/// <summary>
	/// The code for all types calls a method through a pointer, which the native compiler puts into the code of every other instance. Both
	/// methods can have the same code there, but the call is real.
	/// </summary>
	[Test]
	public async Task ACallOfOneInstanceIsInsideAnother()
	{
		ManagedType numbers = Game.Model.GetInstance(box, [Game.Int32]);
		ManagedMethod getter = fixture.AddMethod(box, "GetValue", MethodAttributes.Public, Shared);
		ManagedMethod method = fixture.AddMethod(box, "GetSame", MethodAttributes.Public, Shared);
		LiftedMethod shared = Lift(method, Shared, (t, r) => r.Call(0, Game.Model.GetManagedMethod(SharedBox, getter.Definition, []), [t.Argument(0, SharedBox)]));
		GeneratedBody body = fixture.Generate(shared);
		foreach (ManagedMethod same in (ManagedMethod[])[getter, method])
		{
			LiftedMethod meaning = Lift(same, Game.Int32, Read);
			fixture.Meanings[meaning.Method] = new CalleeMeaning(meaning);
		}

		using (Assert.Multiple())
		{
			await Assert.That(CheckInstance(Lift(method, Game.Int32, Read), shared, body)).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckInstance(Lift(method, Game.Int32, (t, r) => t.Constant(1, 32)), shared, body)).IsNotEqualTo(ProofObligation.None).Because("it does something else");
		}

		Term Read(TermFactory t, EffectRecorder r)
		{
			return r.Load(t.FieldAddress(t.Argument(0, numbers), Value(numbers)), Game.Int32);
		}
	}

	/// <summary>
	/// Another class can use the generic one with a type that only itself may name. The source of the generic class never names it.
	/// </summary>
	[Test]
	public async Task AnInstanceWithAPrivateTypeIsLikeAnyOther()
	{
		TypeDefinition definition = new(null, "Secret", TypeAttributes.NestedPrivate | TypeAttributes.Class, Game.Unit.Definition!.BaseType);
		Game.Unit.Definition.NestedTypes.Add(definition);
		ManagedType secret = Game.Model.GetManagedType(definition);
		ManagedType secrets = Game.Model.GetInstance(box, [secret]);
		ManagedMethod method = fixture.AddMethod(box, "Exchange", MethodAttributes.Public, Shared, Shared);
		LiftedMethod shared = Lift(method, Shared, Exchange(SharedBox, Shared));
		GeneratedBody body = fixture.Generate(shared);

		using (Assert.Multiple())
		{
			await Assert.That(CheckInstance(Lift(method, secret, Exchange(secrets, secret)), shared, body)).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckInstance(Lift(method, secret, (t, r) => r.Load(t.FieldAddress(t.Argument(0, secrets), Value(secrets)), secret)), shared, body))
				.IsNotEqualTo(ProofObligation.None).Because("it stores nothing");
			await Assert.That(fixture.Check(Lift(method, secret, Exchange(secrets, secret)), body).Obligation).IsEqualTo(ProofObligation.AccessibleMembers).Because("a body of its own could not name the type");
		}
	}

	/// <summary>
	/// Nothing says that the parameter is a class, so an object and a value of it are different things in IL.
	/// </summary>
	[Test]
	public async Task AValueOfAParameterIsNoObject()
	{
		TypeSpecification operand = new(new GenericParameterSignature(GenericParameterType.Type, 0));

		using (Assert.Multiple())
		{
			await Assert.That(CheckIl(ObjectType, Shared, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.ValidBody).Because("it is not boxed");
			await Assert.That(CheckIl(ObjectType, Shared, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Box, operand), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.None);
			await Assert.That(CheckIl(Shared, Shared, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Box, operand), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.ValidBody).Because("a box is no value");
			await Assert.That(CheckIl(Shared, ObjectType, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Castclass, operand), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.ValidBody).Because("the type may be no class");
			await Assert.That(CheckIl(Shared, ObjectType, new(CilOpCodes.Ldarg_1), new(CilOpCodes.Isinst, operand), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.ValidBody).Because("the result is an object");
			await Assert.That(CheckIl(Shared, Shared, new(CilOpCodes.Ldnull), new(CilOpCodes.Ret))).IsEqualTo(ProofObligation.ValidBody).Because("the type may have no null");
		}
	}

	private ProofObligation CheckIl(ManagedType returnType, ManagedType parameter, params CilInstruction[] instructions)
	{
		ManagedMethod method = fixture.AddMethod(box, $"Method{box.Methods.Count}", MethodAttributes.Public, returnType, parameter);
		CilMethodBody body = new();
		body.Instructions.AddRange(instructions);
		return fixture.Check(Lift(method, Shared, (t, r) => t.Argument(1, parameter)), new GeneratedBody(body, new Witness([new CutPoint(0, 0, [])], [], []))).Obligation;
	}

	private Func<TermFactory, EffectRecorder, Term?> Exchange(ManagedType owner, ManagedType type)
	{
		return (t, r) =>
		{
			Term address = t.FieldAddress(t.Argument(0, owner), Value(owner));
			Term old = r.Load(address, type);
			r.Store(0, address, type, t.Argument(1, type));
			return old;
		};
	}

	private ManagedField Value(ManagedType owner)
	{
		return Game.Model.GetManagedField(owner, box.Fields.Single(f => f.Name == "value"));
	}

	private LiftedMethod Lift(ManagedMethod method, ManagedType argument, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		return EmissionFixture.Lift(Game.Model.GetManagedMethod(Game.Model.GetInstance(box, [argument]), method.Definition, []), lift);
	}

	private ProofObligation CheckInstance(LiftedMethod instance, LiftedMethod original, GeneratedBody body)
	{
		return new BodyChecker(Game.Model, new SampleTypeLayout(Game.Model), new AccessRules(Game.Model), fixture.Summaries).CheckInstance(instance, original, body).Obligation;
	}

	private string Print(ManagedType? returnType, ManagedType[] parameters, Func<TermFactory, EffectRecorder, Term?> lift)
	{
		ManagedMethod method = fixture.AddMethod(box, $"Method{box.Methods.Count}", MethodAttributes.Public, returnType, parameters);
		return fixture.Print(Lift(method, Shared, lift));
	}
}
