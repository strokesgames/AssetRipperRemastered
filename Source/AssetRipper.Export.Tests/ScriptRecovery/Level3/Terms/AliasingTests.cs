using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Writes and reads real memory of the runtime to see which locations can be the same, and compares that with the rules.
/// </summary>
/// <remarks>
/// Every pair of locations is tried in every arrangement of objects, arrays and by-references. A pair that is the same in one of them
/// must be one that the rules do not tell apart. The other way round, they are only more careful for the fields of a structure behind
/// a by-reference, because a field with an explicit layout could make two structures share memory.
/// </remarks>
internal class AliasingTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task TheRulesSayWhatTheRuntimeDoes()
	{
		List<Location> locations = CreateLocations();
		HashSet<(int, int)> same = [];
		foreach (Arrangement arrangement in CreateArrangements(locations))
		{
			for (int a = 0; a < locations.Count; a++)
			{
				for (int b = 0; b < locations.Count; b++)
				{
					ref int written = ref locations[a].Find(arrangement);
					ref int read = ref locations[b].Find(arrangement);
					int before = read;
					written = unchecked(before + 1);
					if (read != before)
					{
						same.Add((a, b));
					}
				}
			}
		}
		List<string> wrong = [];
		List<string> careful = [];
		for (int a = 0; a < locations.Count; a++)
		{
			for (int b = 0; b < locations.Count; b++)
			{
				bool mayBeSame = MemoryRules.MayAlias(factory, locations[a].Address, locations[b].Address);
				string names = $"{locations[a].Name} and {locations[b].Name}";
				if (!mayBeSame && same.Contains((a, b)))
				{
					wrong.Add(names);
				}
				else if (mayBeSame && !same.Contains((a, b)) && !names.Contains("this.", StringComparison.Ordinal) && !names.Contains("other.", StringComparison.Ordinal))
				{
					careful.Add(names);
				}
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(wrong).IsEmpty().Because("a store would be overlooked");
			await Assert.That(careful).IsEmpty().Because("a value would be read again for no reason");
			await Assert.That(same.Count).IsGreaterThan(locations.Count * 2);
		}
	}

	private List<Location> CreateLocations()
	{
		ManagedField health = game.FindField("Unit", "health");
		ManagedField position = game.FindField("Unit", "position");
		ManagedField x = game.FindField("Point", "X");
		ManagedField y = game.FindField("Point", "Y");
		ManagedType numbers = game.Model.GetArrayType(game.Int32);
		ManagedType numberReference = game.Model.GetByReferenceType(game.Int32);
		ManagedType pointReference = game.Model.GetByReferenceType(game.Point);
		Term firstUnit = factory.Argument(0, game.Unit);
		Term secondUnit = factory.Argument(1, game.Unit);
		Term firstArray = factory.Argument(2, numbers);
		Term secondArray = factory.Argument(3, numbers);
		Term index = factory.Argument(4, game.Int32);
		Term firstPoint = factory.Argument(7, pointReference);
		Term secondPoint = factory.Argument(8, pointReference);
		Term count = factory.FieldAddress(null, game.FindField("Unit", "count"));
		Term size = factory.FieldAddress(null, game.FindField("Registry", "size"));
		return
		[
			new("a.health", factory.FieldAddress(firstUnit, health), w => ref w.Units[0].Health),
			new("b.health", factory.FieldAddress(secondUnit, health), w => ref w.Units[1].Health),
			new("a.position.X", factory.FieldAddress(factory.FieldAddress(firstUnit, position), x), w => ref w.Units[0].Position.X),
			new("a.position.Y", factory.FieldAddress(factory.FieldAddress(firstUnit, position), y), w => ref w.Units[0].Position.Y),
			new("b.position.Y", factory.FieldAddress(factory.FieldAddress(secondUnit, position), y), w => ref w.Units[1].Position.Y),
			new("count", count, w => ref Counters.Count),
			new("size", size, w => ref Counters.Size),
			new("m[i]", factory.ElementAddress(firstArray, index, game.Int32), w => ref w.Arrays[0][w.Index]),
			new("m[i + 1]", factory.ElementAddress(firstArray, factory.Add(index, factory.Int32(1)), game.Int32), w => ref w.Arrays[0][w.Index + 1]),
			new("n[i]", factory.ElementAddress(secondArray, index, game.Int32), w => ref w.Arrays[1][w.Index]),
			new("n[1]", factory.ElementAddress(secondArray, factory.Int32(1), game.Int32), w => ref w.Arrays[1][1]),
			new("p", factory.Argument(5, numberReference), w => ref w.Numbers[0](w)),
			new("q", factory.Argument(6, numberReference), w => ref w.Numbers[1](w)),
			new("this.X", factory.FieldAddress(firstPoint, x), w => ref w.Points[0](w).X),
			new("this.Y", factory.FieldAddress(firstPoint, y), w => ref w.Points[0](w).Y),
			new("other.Y", factory.FieldAddress(secondPoint, y), w => ref w.Points[1](w).Y),
			new("variable", factory.VariableAddress(0, game.Int32), w => ref w.Variables[0].X),
			new("point.X", factory.FieldAddress(factory.VariableAddress(1, game.Point), x), w => ref w.Variables[1].X),
			new("point.Y", factory.FieldAddress(factory.VariableAddress(1, game.Point), y), w => ref w.Variables[1].Y),
			new("result", factory.Result(0, 0, numberReference), w => ref w.Result(w)),
		];
	}

	/// <summary>
	/// The arrangements of two objects, two arrays, an index, and by-references to every place that they can lead to.
	/// </summary>
	private static IEnumerable<Arrangement> CreateArrangements(List<Location> locations)
	{
		// The first locations are outside the frame, so an argument can lead to them.
		Locate[] outside = [.. locations.TakeWhile(l => l.Name != "p").Select(l => l.Find)];
		Locate[] inside = [.. locations.Where(l => l.Name is "variable" or "point.X" or "point.Y").Select(l => l.Find)];
		LocatePoint[] points = [w => ref w.Units[0].Position, w => ref w.Units[1].Position, w => ref w.Elsewhere[0]];
		foreach (bool isOneUnit in (bool[])[false, true])
		{
			foreach (bool isOneArray in (bool[])[false, true])
			{
				for (int choice = 0; choice < outside.Length * points.Length; choice++)
				{
					Arrangement arrangement = new();
					if (isOneUnit)
					{
						arrangement.Units[1] = arrangement.Units[0];
					}
					if (isOneArray)
					{
						arrangement.Arrays[1] = arrangement.Arrays[0];
					}
					arrangement.Index = choice % 2;
					arrangement.Numbers[0] = outside[choice % outside.Length];
					arrangement.Numbers[1] = outside[(choice / points.Length) % outside.Length];
					arrangement.Points[0] = points[choice % points.Length];
					arrangement.Points[1] = points[(choice / 2) % points.Length];
					arrangement.Result = choice % 3 == 0 ? inside[(choice / 3) % inside.Length] : outside[(choice / 2) % outside.Length];
					yield return arrangement;
				}
			}
		}
	}

	private delegate ref int Locate(Arrangement arrangement);

	private delegate ref Pair LocatePoint(Arrangement arrangement);

	/// <summary>
	/// A location as the rules see it, and the real one.
	/// </summary>
	private sealed record Location(string Name, Term Address, Locate Find);

	private struct Pair
	{
		public int X;
		public int Y;
	}

	private sealed class Being
	{
		public int Health;
		public Pair Position;
	}

	private static class Counters
	{
		public static int Count;
		public static int Size;
	}

	/// <summary>
	/// Real objects, and where the by-references lead.
	/// </summary>
	private sealed class Arrangement
	{
		public Being[] Units { get; } = [new(), new()];

		public int[][] Arrays { get; } = [new int[3], new int[3]];

		public int Index { get; set; }

		public Locate[] Numbers { get; } = new Locate[2];

		public LocatePoint[] Points { get; } = new LocatePoint[2];

		/// <summary>
		/// What stands for the variables of the frame, which nothing else can reach.
		/// </summary>
		public Pair[] Variables { get; } = new Pair[2];

		public Pair[] Elsewhere { get; } = new Pair[1];

		public Locate Result { get; set; } = null!;
	}
}
