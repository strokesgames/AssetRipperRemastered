namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The types whose static constructor has run, in the order of their start.
/// </summary>
/// <remarks>
/// A static constructor can start others. If it fails, what those have written is gone too, and they have to run again when somebody needs them.
/// </remarks>
internal sealed class FinishedConstructors
{
	private readonly List<WitnessType> order = [];
	private readonly HashSet<WitnessType> types = [];

	/// <summary>
	/// Whether the static constructor of a type has run or is running.
	/// </summary>
	public bool Contains(WitnessType type)
	{
		return types.Contains(type);
	}

	/// <summary>
	/// Adds a type whose static constructor starts. It counts as finished while it runs, like for a thread that asks for its own class.
	/// </summary>
	/// <returns>What <see cref="Undo"/> needs if it fails.</returns>
	public int Start(WitnessType type)
	{
		types.Add(type);
		order.Add(type);
		return order.Count - 1;
	}

	/// <summary>
	/// Removes a type whose static constructor has failed, and all that have started since then.
	/// </summary>
	/// <param name="start">The result of <see cref="Start"/>.</param>
	/// <returns>The removed types.</returns>
	public WitnessType[] Undo(int start)
	{
		WitnessType[] removed = [.. order.Skip(start)];
		order.RemoveRange(start, removed.Length);
		types.ExceptWith(removed);
		return removed;
	}
}
