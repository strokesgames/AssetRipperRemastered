namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Values that a method compares with something. Numbers near them reach both sides of its conditions.
/// </summary>
internal sealed class WitnessHints
{
	private const int MaximumCount = 60;

	/// <summary>
	/// The whole numbers.
	/// </summary>
	public SortedSet<long> Integers { get; } = [];

	/// <summary>
	/// The numbers with a fraction.
	/// </summary>
	public SortedSet<double> Reals { get; } = [];

	/// <summary>
	/// The strings.
	/// </summary>
	public SortedSet<string> Texts { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The types that objects are cast to.
	/// </summary>
	public HashSet<WitnessType> Casts { get; } = [];

	/// <summary>
	/// The types of the game whose static fields the method reads.
	/// </summary>
	public List<WitnessType> Statics { get; } = [];

	/// <summary>
	/// Adds both sides of a comparison that the machine code has made.
	/// </summary>
	public void AddComparison(ulong a, ulong b, int size, bool isReal)
	{
		if (isReal)
		{
			AddReal(a, size);
			AddReal(b, size);
			return;
		}
		AddInteger(EmulatedProcessor.Extend(a, size));
		AddInteger(EmulatedProcessor.Extend(b, size));
	}

	/// <summary>
	/// Adds the numbers of other hints.
	/// </summary>
	public void AddNumbers(WitnessHints other)
	{
		foreach (long value in other.Integers)
		{
			AddInteger(value);
		}
		foreach (double value in other.Reals.Where(_ => Reals.Count < MaximumCount))
		{
			Reals.Add(value);
		}
	}

	private void AddInteger(long value)
	{
		// Addresses say nothing, because the next run has others.
		if (Integers.Count < MaximumCount && value is > int.MinValue and <= uint.MaxValue)
		{
			Integers.Add(value);
		}
	}

	private void AddReal(ulong bits, int size)
	{
		double value = size == sizeof(float) ? BitConverter.UInt32BitsToSingle(unchecked((uint)bits)) : BitConverter.UInt64BitsToDouble(bits);
		if (Reals.Count < MaximumCount && !double.IsNaN(value))
		{
			Reals.Add(value);
		}
	}
}
