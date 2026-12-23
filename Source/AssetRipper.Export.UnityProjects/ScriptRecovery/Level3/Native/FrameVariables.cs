using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Gives the variables of a method their numbers, in the order in which the method first uses them.
/// </summary>
/// <remarks>
/// A place on the stack becomes a variable when its address is passed as a by-reference, because the type of the parameter says what
/// is there. The same place and type always give the same variable, whichever way through the method leads there. A compiler can put
/// variables of different types at one place if they are not needed at the same time.
/// </remarks>
internal sealed class FrameVariables
{
	private readonly TermFactory terms;
	private readonly Dictionary<StackVariable, FrameVariable> places = [];
	private readonly List<FrameVariable> all = [];
	private readonly List<StackVariable> order = [];

	/// <summary>
	/// All variables in the order of their numbers.
	/// </summary>
	public ImmutableArray<FrameVariable> All => [.. all];

	/// <param name="terms">The factory of the method.</param>
	public FrameVariables(TermFactory terms)
	{
		this.terms = terms;
	}

	/// <summary>
	/// The number of variables so far.
	/// </summary>
	public int Count => all.Count;

	/// <summary>
	/// The address of the variable at a place.
	/// </summary>
	public Term GetAddress(StackVariable place)
	{
		if (!places.TryGetValue(place, out FrameVariable? variable))
		{
			variable = new FrameVariable(all.Count, place.Type);
			places.Add(place, variable);
			all.Add(variable);
			order.Add(place);
		}
		return terms.VariableAddress(variable.Index, variable.Type);
	}

	/// <summary>
	/// Starts to count again, because the method is followed once more from its start.
	/// </summary>
	public void Restart()
	{
		RestartAt(0);
	}

	/// <summary>
	/// Forgets the newest variables, because the last part of the code is followed once more.
	/// </summary>
	/// <param name="count">The value of <see cref="Count"/> before that part.</param>
	public void RestartAt(int count)
	{
		for (int i = all.Count - 1; i >= count; i--)
		{
			places.Remove(order[i]);
		}
		all.RemoveRange(count, all.Count - count);
		order.RemoveRange(count, order.Count - count);
	}
}
