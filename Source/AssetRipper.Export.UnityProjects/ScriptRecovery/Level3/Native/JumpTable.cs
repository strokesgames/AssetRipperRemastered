using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The table of addresses that a <c>switch</c> jumps through.
/// </summary>
/// <remarks>
/// Compilers write such jumps in many ways: the table holds distances from itself or from the start of the binary, a second table can
/// say which entry of the first one belongs to a number, and constants move between the number and the addresses. So nothing is assumed
/// about the instructions. The address of the jump is a term, and it is computed for every number that can arrive.
/// </remarks>
/// <param name="Index">The number that decides. It is less than the number of targets.</param>
/// <param name="Targets">Where the jump leads for each number from zero on.</param>
internal sealed record JumpTable(Term Index, ImmutableArray<ulong> Targets)
{
	/// <summary>
	/// The number of targets that a table can have.
	/// </summary>
	private const int MaximumCount = 1024;

	/// <summary>
	/// Finds the table behind a computed jump.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="target">The address of the jump.</param>
	/// <param name="conditions">What certainly holds. A condition among them has to say how many numbers there are.</param>
	/// <returns>The table, or null if the jump is something else or if a target is not in the method.</returns>
	public static JumpTable? Find(LiftingContext context, Term target, IEnumerable<Term> conditions)
	{
		if (FindIndex(target) is not { } value)
		{
			return null;
		}
		TermFactory terms = context.Terms;
		foreach (Term condition in conditions.OrderBy(c => c.Id))
		{
			if (condition is not { Kind: TermKind.LessUnsigned, Arguments: [Term index, { IsConstant: true } count] } || count.Value > MaximumCount || index.Width != value.Width)
			{
				continue;
			}
			// The table can be read with another number that is only a constant away.
			Term distance = terms.Subtract(value, index);
			if (distance.IsConstant && ReadAll(context, target, value, distance, (int)count.Value) is { } targets)
			{
				return new JumpTable(index, targets);
			}
		}
		return null;
	}

	/// <summary>
	/// The number with which the first table is read, without the instruction that widens it.
	/// </summary>
	private static Term? FindIndex(Term term)
	{
		while (true)
		{
			if (term is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.TableEntry, Subject: Term address } })
			{
				if (FindIndex(address) is { } inner)
				{
					return inner;
				}
				Term[] numbers = [.. address.Arguments.Where(a => !a.Contains(TermContents.RuntimeValue))];
				return numbers is [Term number] && address.Arguments.Length == 2
					? number.Kind is TermKind.ZeroExtend or TermKind.SignExtend ? number.Arguments[0] : number
					: null;
			}
			Term? next = term.Arguments.FirstOrDefault(a => a.Contains(TermContents.RuntimeValue) && a.Tag is not RuntimeValue { Kind: RuntimeValueKind.LoadBias });
			if (next is null)
			{
				return null;
			}
			term = next;
		}
	}

	private static ImmutableArray<ulong>? ReadAll(LiftingContext context, Term target, Term value, Term distance, int count)
	{
		ImmutableArray<ulong>.Builder targets = ImmutableArray.CreateBuilder<ulong>(count);
		for (int i = 0; i < count; i++)
		{
			Term number = context.Terms.Add(context.Terms.Constant((UInt128)i, value.Width), distance);
			Dictionary<Term, Term> known = new() { [value] = number };
			if (Compute(context, target, known) is not { } result || RuntimeValue.GetImageAddress(result) is not { } address || !context.Graph.Contains(address))
			{
				return null;
			}
			targets.Add(address);
		}
		return targets.MoveToImmutable();
	}

	/// <summary>
	/// A term with a number put in and all entries of tables read, or null if there is no such entry.
	/// </summary>
	private static Term? Compute(LiftingContext context, Term term, Dictionary<Term, Term> known)
	{
		Stack<Term> pending = new([term]);
		while (pending.TryPop(out Term? part))
		{
			if (part is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.TableEntry, Subject: Term address } } && !known.ContainsKey(part))
			{
				if (Compute(context, address, known) is not { } place || RuntimeValue.GetImageAddress(place) is not { } start || context.Services.ReadConstant(context.Terms, start, part.Width) is not { } entry)
				{
					return null;
				}
				known.Add(part, entry);
			}
			else if (part.Contains(TermContents.RuntimeValue))
			{
				foreach (Term argument in part.Arguments)
				{
					pending.Push(argument);
				}
			}
		}
		return context.Terms.Substitute(term, known);
	}
}
