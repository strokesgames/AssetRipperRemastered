using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Code in a block that is the code of another method.
/// </summary>
/// <param name="Callee">The other method.</param>
/// <param name="Arguments">Its IL arguments.</param>
/// <param name="Block">The number of the block.</param>
/// <param name="Start">The first effect that belongs to the other method, or where the call can be if none does.</param>
/// <param name="End">The first effect behind it.</param>
/// <param name="Value">What the other method returns, in the terms of the block, or null.</param>
/// <param name="Frames">The variables of the caller that the code uses for itself.</param>
/// <param name="UnusedParts">The number of parts of a returned structure that the block does not use.</param>
/// <param name="IsOpposite">Whether the block only uses the opposite of the <see cref="bool"/> that the other method returns.</param>
internal sealed record InlinedCode(CalleeMeaning Callee, ImmutableArray<Term> Arguments, int Block, int Start, int End, Term? Value, ImmutableArray<CalleeFrame> Frames, int UnusedParts = 0, bool IsOpposite = false) : IComparable<InlinedCode>
{
	/// <summary>
	/// Whether a call explains more than another one: more of the effects, more of the value, and more with fewer arguments. A structure
	/// that has to be put together for the call counts more than its parts would as arguments. A method that returns more than anybody uses,
	/// or the opposite of it, is less likely than one that returns just that.
	/// </summary>
	/// <returns>Zero if nothing makes one of them more likely.</returns>
	public int CompareTo(InlinedCode? other)
	{
		if (other is null)
		{
			return 1;
		}
		int result = (End - Start).CompareTo(other.End - other.Start);
		if (result == 0)
		{
			result = other.UnusedParts.CompareTo(UnusedParts);
		}
		if (result == 0)
		{
			result = GetSize(Value).CompareTo(GetSize(other.Value));
		}
		if (result == 0)
		{
			result = other.IsOpposite.CompareTo(IsOpposite);
		}
		if (result == 0)
		{
			result = other.Arguments.Sum(GetCost).CompareTo(Arguments.Sum(GetCost));
		}
		if (result == 0)
		{
			result = IsAccessor.CompareTo(other.IsAccessor);
		}
		if (result == 0)
		{
			result = other.IsConversion.CompareTo(IsConversion);
		}
		return result;
	}

	/// <summary>
	/// Whether the method belongs to a property or is an operator, which the source has no other name for.
	/// </summary>
	private bool IsAccessor => Callee.Method.Method.Definition.IsSpecialName;

	/// <summary>
	/// Whether this is a longer part of the same block with all of another one inside.
	/// </summary>
	public bool IsAround(InlinedCode other)
	{
		return Block == other.Block && Start <= other.Start && End >= other.End && End - Start > other.End - other.Start;
	}

	private bool IsConversion => Callee.Method.Method.Definition is { IsSpecialName: true, Name.Value: "op_Implicit" or "op_Explicit" };

	private static int GetCost(Term argument)
	{
		return argument.Kind is TermKind.Aggregate && !IsWhole(argument) ? argument.Arguments.Length + 1 : 1;
	}

	/// <summary>
	/// Whether all parts of a structure come from the same place.
	/// </summary>
	private static bool IsWhole(Term structure)
	{
		IEnumerable<Term?> places = structure.Arguments.Select(TermLeaves.Unwrap).Select(l => l.Kind is TermKind.Member ? l.Arguments[0] : TermLeaves.GetRoot(l));
		return places.Distinct().Take(2).ToArray() is [not null];
	}

	private static int GetSize(Term? value)
	{
		HashSet<Term> visited = [];
		if (value is { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] })
		{
			// A comparison and its opposite explain the same.
			value = bit.Kind is TermKind.Not ? bit.Arguments[0] : bit;
		}
		if (value is not null)
		{
			Visit(value);
		}
		return visited.Count;

		void Visit(Term term)
		{
			if (visited.Add(term))
			{
				foreach (Term operand in TermLeaves.GetOperands(term))
				{
					Visit(operand);
				}
			}
		}
	}
}
