using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

/// <summary>
/// The order that stores to the parts of structures get.
/// </summary>
internal class StoreOrderTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly EffectRecorder recorder;

	private ManagedField X => game.FindField("Point", "X");

	private ManagedField Y => game.FindField("Point", "Y");

	private Term Position => terms.FieldAddress(terms.Argument(0, game.Unit), game.FindField("Unit", "position"));

	private Term OtherPosition => terms.FieldAddress(terms.Argument(1, game.Model.GetByReferenceType(game.FindType("Spot"))), game.FindField("Spot", "place"));

	private Term Health => terms.FieldAddress(terms.Argument(0, game.Unit), game.FindField("Unit", "health"));

	public StoreOrderTests()
	{
		recorder = new EffectRecorder(terms, 0, [], []);
	}

	[Test]
	public async Task TheOrderOfThePartsDoesNotMatter()
	{
		Store(terms.FieldAddress(Position, Y), 2);
		Store(Health, 5);
		Store(terms.FieldAddress(Position, X), 1);
		EffectRecorder inOrder = new(terms, 0, [], []);
		inOrder.Store(0, terms.FieldAddress(Position, X), game.Int32, terms.Constant(1, 32));
		inOrder.Store(0, terms.FieldAddress(Position, Y), game.Int32, terms.Constant(2, 32));
		inOrder.Store(0, Health, game.Int32, terms.Constant(5, 32));

		using (Assert.Multiple())
		{
			await Assert.That(Describe()).IsEqualTo("X=1 Y=2 health=5");
			await Assert.That(recorder.Memory).IsSameReferenceAs(inOrder.Memory).Because("loads behind the stores must be the same, too");
		}
	}

	[Test]
	public async Task SimpleFieldsKeepTheirOrder()
	{
		Store(terms.FieldAddress(terms.Argument(0, game.Unit), game.FindField("Unit", "speed")), 7);
		Store(Health, 5);

		await Assert.That(Describe()).IsEqualTo("speed=7 health=5");
	}

	/// <summary>
	/// The reference can lead to the same structure, so nobody knows whether the store through it changes Y or something else.
	/// </summary>
	[Test]
	public async Task AStoreDoesNotPassOneThatMayGoToTheSamePlace()
	{
		Store(terms.FieldAddress(Position, X), 1);
		Store(terms.FieldAddress(OtherPosition, Y), 2);
		Store(terms.FieldAddress(Position, Y), 3);

		await Assert.That(Describe()).IsEqualTo("X=1 Y=2 Y=3");
	}

	[Test]
	public async Task OtherEffectsKeepStoresApart()
	{
		Store(terms.FieldAddress(Position, Y), 2);
		recorder.CheckNotNull(0, terms.Argument(1, game.Unit));
		Store(terms.FieldAddress(Position, X), 1);

		await Assert.That(recorder.Effects.Select(e => e.Kind).SequenceEqual([EffectKind.Store, EffectKind.NullCheck, EffectKind.Store])).IsTrue()
			.Because("whoever catches the exception sees what was stored before");
	}

	[Test]
	public async Task OnlyTheSameValueIsNotStoredTwice()
	{
		Store(terms.FieldAddress(Position, X), 1);
		Store(terms.FieldAddress(Position, Y), 2);
		Store(terms.FieldAddress(Position, Y), 2);
		Store(terms.FieldAddress(Position, X), 1);
		string once = Describe();
		Store(terms.FieldAddress(Position, X), 3);

		using (Assert.Multiple())
		{
			await Assert.That(once).IsEqualTo("X=1 Y=2");
			await Assert.That(Describe()).IsEqualTo("X=1 X=3 Y=2");
			await Assert.That(recorder.Load(terms.FieldAddress(Position, X), game.Int32)).IsSameReferenceAs(terms.Constant(3, 32));
		}
	}

	private void Store(Term address, uint value)
	{
		ManagedType type = ((ManagedField)address.Tag!).Type;
		recorder.Store(0, address, type, terms.Constant(value, type.Width));
	}

	private string Describe()
	{
		return string.Join(" ", recorder.Effects.Select(e => $"{((ManagedField)e.Arguments[0].Tag!).Name}={e.Arguments[1].Value}"));
	}
}
