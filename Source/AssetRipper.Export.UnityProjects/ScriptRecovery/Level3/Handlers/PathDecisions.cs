namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// Goes through all combinations of the ways at some branches, one after the other.
/// </summary>
internal sealed class PathDecisions
{
	private const int MaximumCount = 64;

	private readonly List<bool> choices = [];
	private int position;
	private int count = 1;

	/// <summary>
	/// Chooses the way at the next branch of the current path.
	/// </summary>
	public bool Decide()
	{
		if (position == choices.Count)
		{
			choices.Add(true);
		}
		return choices[position++];
	}

	/// <summary>
	/// Goes to the next path, which starts from the beginning.
	/// </summary>
	/// <returns>False if there is none or if there are too many.</returns>
	public bool MoveNext()
	{
		while (choices.Count > 0 && !choices[^1])
		{
			choices.RemoveAt(choices.Count - 1);
		}
		if (choices.Count == 0 || ++count > MaximumCount)
		{
			return false;
		}
		choices[^1] = false;
		position = 0;
		return true;
	}
}
