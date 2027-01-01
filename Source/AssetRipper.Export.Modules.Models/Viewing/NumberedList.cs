namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Gives each different thing a number, in the order in which they come first.
/// </summary>
/// <param name="comparer">Decides what is the same, or null for the usual rule.</param>
internal sealed class NumberedList<T>(IEqualityComparer<T>? comparer = null) where T : notnull
{
	private readonly Dictionary<T, int> numbers = new(comparer);
	private readonly List<T> items = [];

	/// <summary>
	/// The things. Their place is their number.
	/// </summary>
	public IReadOnlyList<T> Items => items;

	/// <summary>
	/// Gets the number of a thing, which is a new one for something new.
	/// </summary>
	public int GetNumber(T item)
	{
		if (!numbers.TryGetValue(item, out int number))
		{
			number = items.Count;
			numbers.Add(item, number);
			items.Add(item);
		}
		return number;
	}
}
