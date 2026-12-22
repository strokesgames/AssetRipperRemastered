using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class MemoryRuleTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory factory = new(EngineLimits.Default);

	private Term Memory => factory.Memory(0, 0);

	[Test]
	public async Task AStoredValueIsReadBack()
	{
		Term address = Field(Reference(0), "health");
		Term value = factory.Unknown(32);
		Term memory = factory.MemoryUpdate(Memory, address, game.Int32, value);

		await Assert.That(factory.Load(memory, address, game.Int32)).IsSameReferenceAs(value);
	}

	[Test]
	public async Task AStoreToAnotherFieldDoesNotMatter()
	{
		Term unit = Reference(0);
		Term address = Field(unit, "health");
		Term before = factory.Load(Memory, address, game.Int32);

		Term sameObject = Store(Memory, Field(unit, "level"), game.FindField("Unit", "level").Type);
		Term otherObject = Store(Memory, Field(Reference(1), "level"), game.FindField("Unit", "level").Type);
		Term staticField = Store(Memory, factory.FieldAddress(null, game.FindField("Unit", "count")), game.Int32);
		Term element = Store(Memory, factory.ElementAddress(Reference(2), factory.Unknown(32), game.Int32), game.Int32);
		Term variable = Store(Memory, factory.VariableAddress(0, game.Int32), game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(sameObject, address, game.Int32)).IsSameReferenceAs(before);
			await Assert.That(factory.Load(otherObject, address, game.Int32)).IsSameReferenceAs(before);
			await Assert.That(factory.Load(staticField, address, game.Int32)).IsSameReferenceAs(before);
			await Assert.That(factory.Load(element, address, game.Int32)).IsSameReferenceAs(before);
			await Assert.That(factory.Load(variable, address, game.Int32)).IsSameReferenceAs(before);
		}
	}

	[Test]
	public async Task AStoreToTheSameFieldOfAnotherReferenceMatters()
	{
		// Both references can be the same object.
		Term address = Field(Reference(0), "health");
		Term memory = Store(Memory, Field(Reference(1), "health"), game.Int32);

		await Assert.That(factory.Load(memory, address, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, address, game.Int32));
	}

	[Test]
	public async Task AStoreThroughARefParameterMattersForEveryFieldAndElement()
	{
		// int t = count; p = 5; Use(t); may not become p = 5; Use(count); because p can refer to count.
		Term parameter = factory.Argument(1, game.Model.GetByReferenceType(game.Int32));
		Term memory = factory.MemoryUpdate(Memory, parameter, game.Int32, factory.Int32(5));
		Term instanceField = Field(Reference(0), "health");
		Term staticField = factory.FieldAddress(null, game.FindField("Unit", "count"));
		Term element = factory.ElementAddress(Reference(2), factory.Int32(0), game.Int32);
		Term other = factory.Argument(2, game.Model.GetByReferenceType(game.Int32));

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(memory, instanceField, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, instanceField, game.Int32));
			await Assert.That(factory.Load(memory, staticField, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, staticField, game.Int32));
			await Assert.That(factory.Load(memory, element, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, element, game.Int32));
			await Assert.That(factory.Load(memory, other, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, other, game.Int32));
			await Assert.That(factory.Load(memory, parameter, game.Int32)).IsSameReferenceAs(factory.Int32(5));
		}
	}

	[Test]
	public async Task AStoreInAStructureMethodMattersForEveryField()
	{
		// The structure whose method runs can itself be a field of an object.
		Term self = factory.Argument(0, game.Model.GetByReferenceType(game.Point));
		Term x = factory.FieldAddress(self, game.FindField("Point", "X"));
		Term y = factory.FieldAddress(self, game.FindField("Point", "Y"));
		Term nested = factory.FieldAddress(Field(Reference(1), "position"), game.FindField("Point", "Y"));
		Term memory = Store(Memory, x, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(memory, nested, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, nested, game.Int32));
			await Assert.That(factory.Load(memory, y, game.Int32)).IsSameReferenceAs(factory.Load(Memory, y, game.Int32)).Because("X and Y of one structure are different places");
		}
	}

	[Test]
	public async Task FieldsWithAnExplicitLayoutMayOverlap()
	{
		Term self = factory.Argument(0, game.Model.GetByReferenceType(game.FindType("Overlay")));
		Term number = factory.FieldAddress(self, game.FindField("Overlay", "Number"));
		Term real = factory.FieldAddress(self, game.FindField("Overlay", "Real"));
		Term memory = Store(Memory, number, game.Int32);

		await Assert.That(factory.Load(memory, real, game.Single)).IsNotSameReferenceAs(factory.Load(Memory, real, game.Single));
	}

	[Test]
	public async Task TheSameFieldOfAnotherGenericInstanceMatters()
	{
		// Instances over references share their machine code, which may name another instance than the source does.
		TypeDefinition box = game.FindType("Box`1").Definition!;
		ManagedField first = game.Model.GetManagedField(GetBox(game.Unit), box.Fields[0]);
		ManagedField second = game.Model.GetManagedField(GetBox(game.Model.StringType), box.Fields[0]);
		Term reference = factory.Argument(0, game.Model.ObjectType);
		Term address = factory.FieldAddress(reference, first);
		Term memory = factory.MemoryUpdate(Memory, factory.FieldAddress(reference, second), second.Type, factory.Null());

		await Assert.That(factory.Load(memory, address, first.Type)).IsNotSameReferenceAs(factory.Load(Memory, address, first.Type));

		ManagedType GetBox(ManagedType argument)
		{
			return game.Model.GetManagedType(box.MakeGenericInstanceType(false, [argument.Signature]));
		}
	}

	[Test]
	public async Task ElementsWithDifferentIndicesAreDifferent()
	{
		Term array = Reference(0);
		Term index = factory.Unknown(32);
		Term address = factory.ElementAddress(array, index, game.Int32);
		Term next = Store(Memory, factory.ElementAddress(array, factory.Add(index, factory.Int32(1)), game.Int32), game.Int32);
		Term other = Store(Memory, factory.ElementAddress(array, factory.Unknown(32, 1), game.Int32), game.Int32);
		Term otherArray = Store(Memory, factory.ElementAddress(Reference(1), factory.Add(index, factory.Int32(1)), game.Int32), game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(next, address, game.Int32)).IsSameReferenceAs(factory.Load(Memory, address, game.Int32));
			await Assert.That(factory.Load(other, address, game.Int32)).IsNotSameReferenceAs(factory.Load(Memory, address, game.Int32));
			await Assert.That(factory.Load(otherArray, address, game.Int32)).IsSameReferenceAs(factory.Load(Memory, address, game.Int32)).Because("the element is another one, whether the array is or not");
		}
	}

	[Test]
	public async Task AVariableIsOnlyReachedThroughItsAddress()
	{
		Term variable = factory.VariableAddress(0, game.Int32);
		Term parameter = factory.Argument(1, game.Model.GetByReferenceType(game.Int32));
		Term returned = factory.Result(0, 0, game.Model.GetByReferenceType(game.Int32));
		Term before = factory.Load(Memory, variable, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(Store(Memory, parameter, game.Int32), variable, game.Int32)).IsSameReferenceAs(before).Because("an argument is older than the frame");
			await Assert.That(factory.Load(Store(Memory, returned, game.Int32), variable, game.Int32)).IsNotSameReferenceAs(before).Because("a method can return the address it was given");
			await Assert.That(factory.Load(Store(Memory, factory.VariableAddress(1, game.Int32), game.Int32), variable, game.Int32)).IsSameReferenceAs(before);
		}
	}

	[Test]
	public async Task OnlyStoresThatMatterAreRemembered()
	{
		Term address = Field(Reference(0), "health");
		Term uncertain = Field(Reference(1), "health");
		Term unrelated = Field(Reference(0), "speed");

		Term first = Store(Store(Store(Memory, unrelated, game.Single), address, game.Int32, 1), uncertain, game.Int32, 2);
		Term second = Store(Store(Store(Memory, uncertain, game.Int32, 3), address, game.Int32, 1), uncertain, game.Int32, 2);
		Term swapped = Store(Store(Memory, uncertain, game.Int32, 2), address, game.Int32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Load(first, address, game.Int32)).IsSameReferenceAs(factory.Load(second, address, game.Int32)).Because("what was there before the certain store is gone");
			await Assert.That(factory.Load(first, address, game.Int32).Kind).IsEqualTo(TermKind.Load);
			await Assert.That(factory.Load(swapped, address, game.Int32)).IsSameReferenceAs(factory.Int32(1));
		}
	}

	[Test]
	public async Task ReplacingAReferenceCanDecideALoad()
	{
		Term symbol = factory.Symbol(1, 0, 64, game.Unit);
		Term address = Field(Reference(0), "health");
		Term memory = Store(Memory, Field(symbol, "health"), game.Int32, 7);
		Term load = factory.Load(memory, address, game.Int32);
		Dictionary<Term, Term> replacements = [];
		replacements.Add(symbol, Reference(0));

		await Assert.That(factory.Substitute(load, replacements)).IsSameReferenceAs(factory.Int32(7));
	}

	private Term Reference(int index)
	{
		return factory.Argument(index, game.Unit);
	}

	private Term Field(Term container, string name)
	{
		return factory.FieldAddress(container, game.FindField("Unit", name));
	}

	private Term Store(Term memory, Term address, ManagedType type, long value = 1)
	{
		return factory.MemoryUpdate(memory, address, type, factory.SignedConstant(value, type.Width));
	}
}
