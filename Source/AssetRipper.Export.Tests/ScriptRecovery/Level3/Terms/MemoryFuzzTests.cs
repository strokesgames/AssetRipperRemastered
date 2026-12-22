using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

/// <summary>
/// Runs random stores and loads on a real memory and on terms, and checks that every load term has the loaded value.
/// </summary>
/// <remarks>
/// References and by-references get random targets, so that many of them are the same, and by-references point into objects, arrays
/// and static fields.
/// </remarks>
internal class MemoryFuzzTests
{
	private const int Rounds = 3000;
	private const int StepsPerRound = 14;

	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(3)]
	[Arguments(4)]
	public async Task EveryLoadHasTheStoredValue(int seed)
	{
		SampleGame game = new();
		Random random = new(seed);
		string? problem = null;
		int decided = 0;
		for (int round = 0; round < Rounds && problem is null; round++)
		{
			MemoryRound current = new(game, random);
			problem = current.Run();
			decided += current.DecidedLoads;
		}

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(decided).IsGreaterThan(Rounds / 4).Because("many loads have to be decided for the test to say something");
		}
	}

	/// <summary>
	/// One memory with a few references into it.
	/// </summary>
	private sealed class MemoryRound
	{
		private readonly SampleGame game;
		private readonly Random random;
		private readonly TermFactory factory = new(EngineLimits.Default);
		private readonly Dictionary<Term, string> targets = [];
		private readonly Dictionary<Term, int> indices = [];
		private readonly List<Term> addresses = [];

		/// <summary>
		/// The number of loads that a store decided.
		/// </summary>
		public int DecidedLoads { get; private set; }

		public MemoryRound(SampleGame game, Random random)
		{
			this.game = game;
			this.random = random;
			AddAddresses();
		}

		public string? Run()
		{
			Dictionary<string, int> stored = [];
			Term memory = factory.Memory(0, 0);
			for (int step = 0; step < StepsPerRound; step++)
			{
				Term address = addresses[random.Next(addresses.Count)];
				string place = Locate(address);
				if (random.Next(2) == 0)
				{
					int value = random.Next();
					memory = factory.MemoryUpdate(memory, address, game.Int32, factory.Int32(value));
					stored[place] = value;
					continue;
				}
				Term load = factory.Load(memory, address, game.Int32);
				DecidedLoads += load.IsConstant ? 1 : 0;
				int expected = stored.TryGetValue(place, out int last) ? last : InitialValue(place);
				int actual = Evaluate(load);
				if (actual != expected)
				{
					return $"{load} has the value {actual} instead of {expected} at {place}";
				}
			}
			return null;
		}

		private void AddAddresses()
		{
			ManagedField health = game.FindField("Unit", "health");
			ManagedField position = game.FindField("Unit", "position");
			ManagedField x = game.FindField("Point", "X");
			ManagedField y = game.FindField("Point", "Y");
			ManagedType array = game.Model.GetArrayType(game.Int32);
			ManagedType reference = game.Model.GetByReferenceType(game.Int32);
			ManagedType pointReference = game.Model.GetByReferenceType(game.Point);
			addresses.Add(factory.FieldAddress(null, game.FindField("Unit", "count")));
			addresses.Add(factory.FieldAddress(null, game.FindField("Registry", "size")));
			addresses.Add(factory.VariableAddress(0, game.Int32));
			addresses.Add(factory.VariableAddress(1, game.Int32));
			for (int i = 0; i < 3; i++)
			{
				Term unit = factory.Argument(i, game.Unit);
				targets.Add(unit, $"unit{random.Next(2)}");
				addresses.Add(factory.FieldAddress(unit, health));
				addresses.Add(factory.FieldAddress(factory.FieldAddress(unit, position), x));
				addresses.Add(factory.FieldAddress(factory.FieldAddress(unit, position), y));
			}
			for (int i = 0; i < 2; i++)
			{
				Term elements = factory.Argument(10 + i, array);
				Term index = factory.Unknown(32, i);
				targets.Add(elements, $"array{random.Next(2)}");
				indices.Add(index, random.Next(2));
				addresses.Add(factory.ElementAddress(elements, index, game.Int32));
				addresses.Add(factory.ElementAddress(elements, factory.Add(index, factory.Int32(1)), game.Int32));
			}
			List<Term> existing = [.. addresses];
			for (int i = 0; i < 2; i++)
			{
				Term parameter = factory.Argument(20 + i, reference);
				// An argument cannot point to a variable of the method, but a returned reference can.
				List<Term> outside = [.. existing.Where(a => a.Kind is not TermKind.VariableAddress)];
				targets.Add(parameter, Locate(outside[random.Next(outside.Count)]));
				addresses.Add(parameter);
				Term returned = factory.Result(0, i, reference);
				targets.Add(returned, Locate(existing[random.Next(existing.Count)]));
				addresses.Add(returned);
				Term self = factory.Argument(30 + i, pointReference);
				targets.Add(self, $"unit{random.Next(2)}.position");
				addresses.Add(factory.FieldAddress(self, x));
				addresses.Add(factory.FieldAddress(self, y));
			}
		}

		/// <summary>
		/// The real place an address stands for in this round.
		/// </summary>
		private string Locate(Term address)
		{
			if (targets.TryGetValue(address, out string? target))
			{
				return target;
			}
			return address.Kind switch
			{
				TermKind.FieldAddress when address.Arguments.IsEmpty => address.Tag!.ToString()!,
				TermKind.FieldAddress => $"{Locate(address.Arguments[0])}.{((ManagedField)address.Tag!).Name}",
				TermKind.ElementAddress => $"{Locate(address.Arguments[0])}[{Evaluate(address.Arguments[1])}]",
				_ => address.ToString(),
			};
		}

		private int Evaluate(Term term)
		{
			switch (term.Kind)
			{
				case TermKind.Constant:
					return (int)term.Value;
				case TermKind.Symbol:
					return indices[term];
				case TermKind.Linear:
					return Evaluate(term.Arguments[0]) + (int)term.Value;
				case TermKind.Load:
					string place = Locate(term.Arguments[1]);
					for (Term memory = term.Arguments[0]; memory.Kind is TermKind.MemoryUpdate; memory = memory.Arguments[0])
					{
						if (Locate(memory.Arguments[1]) == place)
						{
							return Evaluate(memory.Arguments[2]);
						}
					}
					return InitialValue(place);
				default:
					throw new NotSupportedException(term.ToString());
			}
		}

		private static int InitialValue(string place)
		{
			return place.Aggregate(17, (hash, c) => unchecked(hash * 31 + c));
		}
	}
}
