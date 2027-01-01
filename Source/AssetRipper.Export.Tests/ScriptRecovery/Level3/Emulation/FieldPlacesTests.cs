namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks where the witness puts the fields of generic types.
/// </summary>
internal class FieldPlacesTests
{
	/// <summary>
	/// A structure with a static field of its own type, in front of the fields that make its size.
	/// </summary>
	[Test]
	public async Task StaticFieldCanHaveTheTypeItself()
	{
		(int Size, int Alignment)?[] sizes = [null, (4, 4), (8, 8)];
		int[] places = [-1, -1, -1];
		FieldPlaces.Find([true, false, false], 0, i => sizes[i] ?? (GetEnd(1, 2), 8), (i, offset) => places[i] = offset);
		await Assert.That(places).IsEquivalentTo([0, 0, 8]);

		int GetEnd(params int[] fields)
		{
			return fields.Max(f => places[f] < 0 ? throw new InvalidOperationException("The size is not known yet.") : places[f] + sizes[f]!.Value.Size);
		}
	}

	/// <summary>
	/// Fields begin at a multiple of their alignment, static ones count on their own, and constants have no place.
	/// </summary>
	[Test]
	public async Task FieldsAreOneBehindTheOther()
	{
		(int Size, int Alignment)[] sizes = [(1, 1), (8, 8), (4, 4), (0, 1), (2, 2)];
		int[] places = [-1, -1, -1, -1, -1];
		FieldPlaces.Find([false, true, null, false, false], 16, i => sizes[i], (i, offset) => places[i] = offset);
		await Assert.That(places).IsEquivalentTo([16, 0, -1, 17, 18]);
	}
}
