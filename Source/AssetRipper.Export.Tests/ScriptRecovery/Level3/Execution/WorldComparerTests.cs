namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// What counts as the same in the objects of two runs.
/// </summary>
internal class WorldComparerTests
{
	private readonly WorldTypes first = new(typeof(WorldComparerTests).Assembly);
	private readonly WorldTypes second = new(typeof(WorldComparerTests).Assembly);

	/// <summary>
	/// A static field can still have a delegate from the values of an earlier method. It leads to the objects of the test, which differ.
	/// </summary>
	[Test]
	public async Task ADelegateFromAnEarlierRunIsTheSame()
	{
		object? a = Create(first, typeof(Func<int, bool>));
		Create(second, typeof(IWorldPart));
		object? b = Create(second, typeof(Func<int, bool>));
		WorldComparer comparer = new(CreateWorld(first), CreateWorld(second));

		using (Assert.Multiple())
		{
			await Assert.That(a).IsNotNull();
			await Assert.That(comparer.FindDifference(a, b, "field")).IsNull();
			await Assert.That(comparer.FindDifference(a, (Func<int, bool>)IsPositive, "field")).IsNotNull();
			await Assert.That(comparer.FindDifference((Func<int, bool>)IsPositive, (Func<int, bool>)IsNegative, "field")).IsNotNull();
			await Assert.That(comparer.FindDifference((Func<int, bool>)new WorldPart(1).IsNumber, (Func<int, bool>)new WorldPart(2).IsNumber, "field")).IsNotNull().Because("the object of a delegate counts");
		}
	}

	private static object? Create(WorldTypes types, Type type)
	{
		// One of a few values is null.
		RandomWorld world = CreateWorld(types);
		object? value = null;
		for (int i = 0; i < 100 && value is null; i++)
		{
			world.TryCreate(type, 1, out value);
		}
		return value;
	}

	private static RandomWorld CreateWorld(WorldTypes types)
	{
		return new RandomWorld(types, new ValueHints([], [], [], []), 1);
	}

	private static bool IsPositive(int number)
	{
		return number > 0;
	}

	private static bool IsNegative(int number)
	{
		return number < 0;
	}

	private interface IWorldPart
	{
		bool IsNumber(int other);
	}

	private sealed class WorldPart(int number) : IWorldPart
	{
		public bool IsNumber(int other)
		{
			return number == other;
		}
	}
}
