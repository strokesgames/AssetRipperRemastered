using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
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
internal sealed record InlinedCode(CalleeMeaning Callee, ImmutableArray<Term> Arguments, int Block, int Start, int End, Term? Value) : IComparable<InlinedCode>
{
	/// <summary>
	/// Whether a call explains more than another one: more of the effects, more of the value, and more with fewer arguments.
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
			result = GetSize(Value).CompareTo(GetSize(other.Value));
		}
		if (result == 0)
		{
			result = other.Arguments.Length.CompareTo(Arguments.Length);
		}
		if (result == 0)
		{
			result = IsAccessor.CompareTo(other.IsAccessor);
		}
		return result;
	}

	/// <summary>
	/// The forms in which other code can use a return value: the value itself or, for a <see cref="bool"/>, its bit and the opposite.
	/// </summary>
	public static IEnumerable<(Term Form, bool IsOpposite)> GetForms(Term value)
	{
		if (value is not { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] })
		{
			yield return (value, false);
			yield break;
		}
		yield return (bit, false);
		if (bit.Kind is TermKind.Not)
		{
			yield return (bit.Arguments[0], true);
		}
	}

	/// <summary>
	/// Whether the method belongs to a property or is an operator, which the source has no other name for.
	/// </summary>
	private bool IsAccessor => Callee.Method.Method.Definition.IsSpecialName;

	private static int GetSize(Term? value)
	{
		HashSet<Term> visited = [];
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
