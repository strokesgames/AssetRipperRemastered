using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class ManagedModelTests
{
	private readonly SampleGame game = new();

	[Test]
	public async Task ATypeIsTheSameObjectHoweverItIsNamed()
	{
		TypeDefinition unit = game.Unit.Definition!;
		TypeReference reference = new(game.Scripts, new AssemblyReference(game.Scripts.Assembly!), null, "Unit");

		using (Assert.Multiple())
		{
			await Assert.That(game.Model.GetManagedType(unit.ToTypeSignature())).IsSameReferenceAs(game.Unit);
			await Assert.That(game.Model.GetManagedType(reference)).IsSameReferenceAs(game.Unit);
			await Assert.That(game.Model.GetManagedType(new TypeSpecification(unit.ToTypeSignature()))).IsSameReferenceAs(game.Unit);
			await Assert.That(game.Model.GetManagedType(unit.ToTypeSignature().MakeSzArrayType())).IsSameReferenceAs(game.Model.GetArrayType(game.Unit));
			await Assert.That(game.Model.GetManagedType(unit.ToTypeSignature().MakeByReferenceType())).IsSameReferenceAs(game.Model.GetByReferenceType(game.Unit));
			await Assert.That(game.Model.GetArrayType(game.Unit)).IsNotSameReferenceAs(game.Model.GetArrayType(game.Int32));
			await Assert.That(game.Model.GetManagedType(game.Model.ObjectType.Definition!)).IsSameReferenceAs(game.Model.ObjectType);
		}
	}

	[Test]
	[Arguments("Boolean", ManagedTypeKind.Integer, 8, false)]
	[Arguments("Char", ManagedTypeKind.Integer, 16, false)]
	[Arguments("SByte", ManagedTypeKind.Integer, 8, true)]
	[Arguments("Byte", ManagedTypeKind.Integer, 8, false)]
	[Arguments("Int16", ManagedTypeKind.Integer, 16, true)]
	[Arguments("UInt16", ManagedTypeKind.Integer, 16, false)]
	[Arguments("Int32", ManagedTypeKind.Integer, 32, true)]
	[Arguments("UInt32", ManagedTypeKind.Integer, 32, false)]
	[Arguments("Int64", ManagedTypeKind.Integer, 64, true)]
	[Arguments("UInt64", ManagedTypeKind.Integer, 64, false)]
	[Arguments("IntPtr", ManagedTypeKind.Integer, 64, true)]
	[Arguments("UIntPtr", ManagedTypeKind.Integer, 64, false)]
	[Arguments("Single", ManagedTypeKind.Float, 32, false)]
	[Arguments("Double", ManagedTypeKind.Float, 64, false)]
	[Arguments("Void", ManagedTypeKind.Void, 0, false)]
	[Arguments("String", ManagedTypeKind.Reference, 64, false)]
	[Arguments("Object", ManagedTypeKind.Reference, 64, false)]
	public async Task PrimitiveTypesHaveTheirWidth(string name, ManagedTypeKind kind, int width, bool isSigned)
	{
		TypeDefinition definition = game.Model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.Single(t => t.Name == name);
		ManagedType type = game.Model.GetManagedType(definition);

		using (Assert.Multiple())
		{
			await Assert.That(type.Kind).IsEqualTo(kind);
			await Assert.That(type.Width).IsEqualTo(width);
			await Assert.That(type.IsSigned).IsEqualTo(isSigned);
			await Assert.That(type.IsBoolean).IsEqualTo(name == "Boolean");
		}
	}

	[Test]
	public async Task OtherTypesAreClassified()
	{
		ManagedType mode = game.FindType("Mode");

		using (Assert.Multiple())
		{
			await Assert.That(game.Point.Kind).IsEqualTo(ManagedTypeKind.Struct);
			await Assert.That(game.Point.Width).IsEqualTo(0);
			await Assert.That(mode.Kind).IsEqualTo(ManagedTypeKind.Integer);
			await Assert.That(mode.Width).IsEqualTo(8).Because("the enum is based on byte");
			await Assert.That(mode.IsEnum).IsTrue();
			await Assert.That(mode.IsBoolean).IsFalse();
			await Assert.That(game.Unit.Kind).IsEqualTo(ManagedTypeKind.Reference);
			await Assert.That(game.Model.GetByReferenceType(game.Int32).Kind).IsEqualTo(ManagedTypeKind.ByReference);
			await Assert.That(game.Registry.HasStaticConstructor).IsTrue();
			await Assert.That(game.Unit.HasStaticConstructor).IsFalse();
			await Assert.That(game.FindType("Overlay").HasExplicitLayout).IsTrue();
		}
	}

	[Test]
	public async Task ATypeWithThePrimitiveNameInAnotherAssemblyIsAStructure()
	{
		TypeDefinition fake = new("System", "Int32", game.Point.Definition!.Attributes, game.Point.Definition.BaseType);
		game.Scripts.TopLevelTypes.Add(fake);

		await Assert.That(game.Model.GetManagedType(fake).Kind).IsEqualTo(ManagedTypeKind.Struct);
	}

	[Test]
	public async Task GenericArgumentsReplaceParameters()
	{
		TypeDefinition box = game.FindType("Box`1").Definition!;
		ManagedType boxOfInt32 = game.Model.GetManagedType(box.MakeGenericInstanceType(false, [game.Scripts.CorLibTypeFactory.Int32]));
		ManagedMethod convert = game.Model.GetManagedMethod(boxOfInt32, box.Methods.Single(m => m.Name == "Convert"), [game.Unit]);
		ManagedField value = game.Model.GetManagedField(boxOfInt32, box.Fields[0]);

		using (Assert.Multiple())
		{
			await Assert.That(boxOfInt32.HasGenericParameters).IsFalse();
			await Assert.That(boxOfInt32.GenericArguments[0]).IsSameReferenceAs(game.Int32);
			await Assert.That(value.Type).IsSameReferenceAs(game.Int32);
			await Assert.That(convert.ReturnType).IsSameReferenceAs(game.Unit);
			await Assert.That(convert.ArgumentTypes[1]).IsSameReferenceAs(game.Int32);
			await Assert.That(convert.IsGeneric).IsTrue();
			await Assert.That(game.FindType("Box`1").HasGenericParameters).IsTrue();
			await Assert.That(game.FindField("Box`1", "value").Type.Kind).IsEqualTo(ManagedTypeKind.GenericParameter);
			await Assert.That(value).IsNotSameReferenceAs(game.FindField("Box`1", "value"));
		}
	}

	[Test]
	public async Task ReferencesInAGenericMethodUseItsArguments()
	{
		TypeDefinition box = game.FindType("Box`1").Definition!;
		ManagedType boxOfInt32 = game.Model.GetManagedType(box.MakeGenericInstanceType(false, [game.Scripts.CorLibTypeFactory.Int32]));
		ManagedMethod get = game.Model.GetManagedMethod(boxOfInt32, box.Methods.Single(m => m.Name == "Get"), []);
		TypeSpecification self = new(box.MakeGenericInstanceType(false, [new GenericParameterSignature(GenericParameterType.Type, 0)]));
		MemberReference reference = new(self, "value", box.Fields[0].Signature);

		await Assert.That(game.Model.GetManagedField(reference, get)).IsSameReferenceAs(game.Model.GetManagedField(boxOfInt32, box.Fields[0]));
	}

	[Test]
	public async Task ThisIsTheFirstArgument()
	{
		ManagedMethod attack = game.FindMethod("Unit", "Attack");
		ManagedMethod getX = game.FindMethod("Point", "GetX");
		ManagedMethod getCount = game.FindMethod("Unit", "GetCount");

		using (Assert.Multiple())
		{
			await Assert.That(attack.ArgumentTypes.SequenceEqual([game.Unit, game.Unit])).IsTrue();
			await Assert.That(getX.ArgumentTypes[0]).IsSameReferenceAs(game.Model.GetByReferenceType(game.Point));
			await Assert.That(getCount.ArgumentTypes.IsEmpty).IsTrue();
			await Assert.That(getCount.IsStatic).IsTrue();
			await Assert.That(game.FindMethod("Unit", ".ctor").IsInstanceConstructor).IsTrue();
			await Assert.That(game.FindMethod("Registry", ".cctor").IsInstanceConstructor).IsFalse();
		}
	}

	[Test]
	public async Task BaseTypesAndAssignmentsFollowTheHierarchy()
	{
		ManagedType entity = game.FindType("Entity");

		using (Assert.Multiple())
		{
			await Assert.That(game.Model.GetBaseType(game.Unit)).IsSameReferenceAs(entity);
			await Assert.That(game.Model.GetBaseType(entity)).IsSameReferenceAs(game.Model.ObjectType);
			await Assert.That(game.Model.GetBaseType(game.Model.ObjectType)).IsNull();
			await Assert.That(game.Model.GetBaseType(game.Model.GetArrayType(game.Unit))).IsNull();
			await Assert.That(game.Model.IsAssignable(game.Unit, entity)).IsTrue();
			await Assert.That(game.Model.IsAssignable(entity, game.Unit)).IsFalse();
		}
	}

	[Test]
	public async Task EveryObjectIsAssignableToObject()
	{
		ManagedModel model = game.Model;

		using (Assert.Multiple())
		{
			await Assert.That(model.IsAssignable(model.StringType, model.ObjectType)).IsTrue();
			await Assert.That(model.IsAssignable(game.Int32, model.ObjectType)).IsTrue().Because("a value stands for its box");
			await Assert.That(model.IsAssignable(game.Point, model.ObjectType)).IsTrue();
			await Assert.That(model.IsAssignable(model.GetArrayType(game.Int32), model.ObjectType)).IsTrue();
			await Assert.That(model.IsAssignable(model.ObjectType, model.StringType)).IsFalse();
			await Assert.That(model.IsAssignable(game.Int32, game.Int64)).IsFalse();
			await Assert.That(model.IsAssignable(game.FindType("Mode"), game.Byte)).IsTrue().Because("an enum is a number to IL");
			await Assert.That(model.IsAssignable(game.Single, game.Int32)).IsFalse();
			await Assert.That(model.IsAssignable(model.GetByReferenceType(game.Int32), model.ObjectType)).IsFalse();
		}
	}

	[Test]
	public async Task ArraysOfReferencesFollowTheirElements()
	{
		ManagedModel model = game.Model;
		ManagedType entities = model.GetArrayType(game.FindType("Entity"));
		ManagedType units = model.GetArrayType(game.Unit);
		ManagedType array = model.GetManagedType(model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes.Single(t => t.Name == "Array"));
		ManagedType grid = model.GetManagedType(game.Unit.Signature.MakeArrayType(2));

		using (Assert.Multiple())
		{
			await Assert.That(model.IsAssignable(units, entities)).IsTrue();
			await Assert.That(model.IsAssignable(entities, units)).IsFalse();
			await Assert.That(model.IsAssignable(units, array)).IsTrue();
			await Assert.That(model.IsAssignable(array, units)).IsFalse();
			await Assert.That(model.IsAssignable(grid, units)).IsFalse();
			await Assert.That(model.IsAssignable(model.GetArrayType(game.Int32), model.GetArrayType(model.ObjectType))).IsFalse().Because("numbers in an array are not boxed");
			await Assert.That(model.IsAssignable(model.GetArrayType(units), model.GetArrayType(entities))).IsTrue();
		}
	}

	[Test]
	[Arguments(GenericParameterAttributes.NonVariant, false, false)]
	[Arguments(GenericParameterAttributes.Covariant, true, false)]
	[Arguments(GenericParameterAttributes.Contravariant, false, true)]
	public async Task InterfacesFollowTheVarianceOfTheirParameters(GenericParameterAttributes variance, bool isAssignableToBase, bool isAssignableToDerived)
	{
		TypeDefinition source = new(null, "ISource`1", TypeAttributes.Interface | TypeAttributes.Abstract | TypeAttributes.Public);
		source.GenericParameters.Add(new GenericParameter("T", variance));
		game.Scripts.TopLevelTypes.Add(source);
		TypeDefinition unit = game.Unit.Definition!;
		TypeDefinition entity = game.FindType("Entity").Definition!;
		unit.Interfaces.Add(new InterfaceImplementation(new TypeSpecification(source.MakeGenericInstanceType(false, [unit.ToTypeSignature()]))));
		TypeDefinition elite = new(null, "Elite", TypeAttributes.Public, unit);
		game.Scripts.TopLevelTypes.Add(elite);
		ManagedType eliteType = game.Model.GetManagedType(elite);

		using (Assert.Multiple())
		{
			await Assert.That(game.Model.IsAssignable(eliteType, SourceOf(unit))).IsTrue().Because("the interface of the base type counts too");
			await Assert.That(game.Model.IsAssignable(eliteType, SourceOf(entity))).IsEqualTo(isAssignableToBase);
			await Assert.That(game.Model.IsAssignable(eliteType, SourceOf(elite))).IsEqualTo(isAssignableToDerived);
			await Assert.That(game.Model.IsAssignable(SourceOf(unit), eliteType)).IsFalse();
		}

		ManagedType SourceOf(TypeDefinition argument)
		{
			return game.Model.GetManagedType(source.MakeGenericInstanceType(false, [argument.ToTypeSignature()]));
		}
	}

	[Test]
	public async Task AMemberThatDoesNotResolveIsAStub()
	{
		TypeReference missing = new(game.Scripts, new AssemblyReference(game.Scripts.Assembly!), "Missing", "Type");

		StubException? exception = await Assert.That(() => game.Model.GetManagedType(missing)).Throws<StubException>();

		await Assert.That(exception!.Reason).IsEqualTo(StubReason.UnresolvedMetadata);
	}

	/// <summary>
	/// Whoever looks for an interface and finds it before the missing one gets an answer, no matter how often it was asked.
	/// </summary>
	[Test]
	public async Task AMissingInterfaceDoesNotHideTheOnesBeforeIt()
	{
		TypeDefinition known = new(null, "IKnown", TypeAttributes.Interface | TypeAttributes.Abstract | TypeAttributes.Public);
		game.Scripts.TopLevelTypes.Add(known);
		ManagedType knownType = game.Model.GetManagedType(known);
		TypeDefinition unit = game.Unit.Definition!;
		unit.Interfaces.Add(new InterfaceImplementation(known));
		unit.Interfaces.Add(new InterfaceImplementation(new TypeReference(game.Scripts, new AssemblyReference(game.Scripts.Assembly!), "Missing", "IType")));

		using (Assert.Multiple())
		{
			for (int i = 0; i < 2; i++)
			{
				await Assert.That(game.Model.GetInterfaces(game.Unit).First()).IsSameReferenceAs(knownType);
				await Assert.That(() => game.Model.GetInterfaces(game.Unit).Count()).Throws<StubException>();
				await Assert.That(game.Model.IsAssignable(game.Unit, knownType)).IsTrue();
			}
		}
	}

	[Test]
	public async Task ThreadsGetTheSameObjects()
	{
		ManagedType[] results = new ManagedType[64];
		Parallel.For(0, results.Length, i => results[i] = game.Model.GetArrayType(game.Model.GetArrayType(game.Unit)));

		await Assert.That(results.Distinct().Count()).IsEqualTo(1);
	}

	[Test]
	public async Task StaticTypesAreFoundFromTerms()
	{
		TermFactory terms = new(EngineLimits.Default);
		ManagedModel model = game.Model;
		ManagedType entity = game.FindType("Entity");
		ManagedField health = game.FindField("Unit", "health");

		using (Assert.Multiple())
		{
			await Assert.That(StaticTypes.Find(model, terms.Argument(0, game.Unit))).IsSameReferenceAs(game.Unit);
			await Assert.That(StaticTypes.Find(model, terms.Argument(0, game.Boolean))).IsSameReferenceAs(game.Boolean);
			await Assert.That(StaticTypes.Find(model, terms.StringLiteral("a"))).IsSameReferenceAs(model.StringType);
			await Assert.That(StaticTypes.Find(model, terms.FieldAddress(terms.Argument(0, game.Unit), health))).IsSameReferenceAs(model.GetByReferenceType(game.Int32));
			await Assert.That(StaticTypes.Find(model, Choose(terms.Argument(0, game.Unit), terms.Argument(1, entity)))).IsSameReferenceAs(entity);
			await Assert.That(StaticTypes.Find(model, Choose(terms.Null(), terms.Argument(1, entity)))).IsSameReferenceAs(entity);
			await Assert.That(StaticTypes.Find(model, Choose(terms.StringLiteral("a"), terms.Argument(1, entity)))).IsNull();
			await Assert.That(StaticTypes.Find(model, terms.Null())).IsNull();
		}

		Term Choose(Term a, Term b)
		{
			return terms.IfThenElse(terms.Symbol(0, 0, 1, null), a, b);
		}
	}
}
