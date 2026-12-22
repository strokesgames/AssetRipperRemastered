using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using GenericParameter = AsmResolver.DotNet.GenericParameter;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class VirtualSlotResolverTests
{
	private const MethodAttributes New = MethodAttributes.Virtual | MethodAttributes.NewSlot;
	private const MethodAttributes Override = MethodAttributes.Virtual;

	private readonly SampleGame game = new();
	private readonly Dictionary<MethodDefinition, int> slots = [];

	private VirtualSlotResolver Resolver => new(game.Model, m => slots.TryGetValue(m, out int slot) ? slot : null);

	private MethodDefinition AddMethod(TypeDefinition type, string name, MethodAttributes attributes, int slot)
	{
		MethodDefinition method = type.AddMethod(name, attributes, type.DeclaringModule!.CorLibTypeFactory.Void);
		slots.Add(method, slot);
		return method;
	}

	private ManagedMethod? Find(TypeDefinition type, int slot)
	{
		return Resolver.FindVirtualMethod(game.Model.GetManagedType(type), slot);
	}

	[Test]
	public async Task ASlotBelongsToTheMethodThatIntroducedIt()
	{
		TypeDefinition animal = game.Scripts.AddType(null, "Animal");
		TypeDefinition dog = game.Scripts.AddType(null, "Dog", animal);
		TypeDefinition puppy = game.Scripts.AddType(null, "Puppy", dog);
		MethodDefinition toString = AddMethod(game.Model.ObjectType.Definition!, "ToString", New, 3);
		AddMethod(animal, "ToString", Override, 3);
		MethodDefinition speak = AddMethod(animal, "Speak", New, 4);
		AddMethod(dog, "Speak", Override, 4);
		MethodDefinition run = AddMethod(dog, "Run", New, 5);
		animal.AddMethod("Sleep", 0, game.Scripts.CorLibTypeFactory.Void);

		using (Assert.Multiple())
		{
			await Assert.That(Find(puppy, 3)?.Definition).IsEqualTo(toString);
			await Assert.That(Find(puppy, 4)?.Definition).IsEqualTo(speak);
			await Assert.That(Find(dog, 4)?.Definition).IsEqualTo(speak);
			await Assert.That(Find(puppy, 5)?.Definition).IsEqualTo(run);
			await Assert.That(Find(animal, 5)).IsNull();
			await Assert.That(Find(puppy, 9)).IsNull();
		}
	}

	[Test]
	public async Task AMethodOfAGenericBaseHasItsArguments()
	{
		TypeDefinition box = game.FindType("Box`1").Definition!;
		AddMethod(box, "Open", New, 4);
		TypeDefinition numbers = game.Scripts.AddType(null, "Numbers", box.MakeGenericInstanceType(false, [game.Int32.Signature]).ToTypeDefOrRef());

		using (Assert.Multiple())
		{
			await Assert.That(Find(numbers, 4)?.Owner).IsEqualTo(game.Model.GetManagedType(box.MakeGenericInstanceType(false, [game.Int32.Signature])));
			await Assert.That(Find(box, 4)).IsNull().Because("the arguments are not known");
		}
	}

	[Test]
	public async Task WhatIsNotCertainIsNotFound()
	{
		TypeDefinition type = game.Scripts.AddType(null, "Strange");
		AddMethod(type, "First", New, 4);
		AddMethod(type, "Second", New, 4);
		MethodDefinition generic = AddMethod(type, "Generic", New, 5);
		generic.GenericParameters.Add(new GenericParameter("T"));

		using (Assert.Multiple())
		{
			await Assert.That(Find(type, 4)).IsNull().Because("two methods claim the slot");
			await Assert.That(Find(type, 5)).IsNull().Because("the slot of a generic method does not say which instance is meant");
			await Assert.That(Resolver.FindVirtualMethod(game.Point, 4)).IsNull();
			await Assert.That(Resolver.FindVirtualMethod(game.Model.GetArrayType(game.Int32), 4)).IsNull();
		}
	}

	[Test]
	public async Task AnInterfaceHasSlotsOfItsOwnAndThoseOfObject()
	{
		TypeDefinition thing = game.Scripts.AddInterface("IThing");
		MethodDefinition use = AddMethod(thing, "Use", New | MethodAttributes.Abstract, 0);
		MethodDefinition toString = AddMethod(game.Model.ObjectType.Definition!, "ToString", New, 3);
		ManagedType type = game.Model.GetManagedType(thing);

		using (Assert.Multiple())
		{
			await Assert.That(Resolver.FindInterfaceMethod(type, 0)?.Definition).IsEqualTo(use);
			await Assert.That(Resolver.FindInterfaceMethod(type, 1)).IsNull();
			await Assert.That(Resolver.FindInterfaceMethod(game.Unit, 0)).IsNull();
			await Assert.That(Resolver.FindVirtualMethod(type, 3)?.Definition).IsEqualTo(toString);
			await Assert.That(Resolver.FindVirtualMethod(type, 0)).IsNull();
		}
	}
}
