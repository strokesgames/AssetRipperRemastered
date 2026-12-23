using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// What is known about the locals and the evaluation stack of <c>MoveNext</c> at an instruction.
/// </summary>
/// <param name="Assigned">The indices of the locals that have certainly got a value since the method was called.</param>
/// <param name="Numbers">The locals that certainly have a certain number.</param>
/// <param name="Stack">The values on the stack, the last one on top.</param>
internal sealed record IteratorFacts(ImmutableHashSet<int> Assigned, ImmutableDictionary<int, int> Numbers, ImmutableArray<IteratorValue> Stack)
{
	/// <summary>
	/// What is known at the start of the method.
	/// </summary>
	public static IteratorFacts Empty { get; } = new(ImmutableHashSet<int>.Empty, ImmutableDictionary<int, int>.Empty, []);

	/// <summary>
	/// Notes that a local gets a value.
	/// </summary>
	/// <param name="local">The index of the local.</param>
	/// <param name="number">The value if it is a known number, or null.</param>
	public IteratorFacts Assign(int local, int? number)
	{
		return this with { Assigned = Assigned.Add(local), Numbers = number is { } known ? Numbers.SetItem(local, known) : Numbers.Remove(local) };
	}

	/// <summary>
	/// What holds on two ways to the same instruction, or null if the stacks do not fit together.
	/// </summary>
	public IteratorFacts? Join(IteratorFacts other)
	{
		if (Stack.Length != other.Stack.Length)
		{
			return null;
		}
		ImmutableArray<IteratorValue>.Builder stack = ImmutableArray.CreateBuilder<IteratorValue>(Stack.Length);
		foreach ((IteratorValue a, IteratorValue b) in Stack.Zip(other.Stack))
		{
			if (a != b && !(a.IsPlain && b.IsPlain))
			{
				return null;
			}
			stack.Add(a == b ? a : default);
		}
		ImmutableDictionary<int, int> numbers = Numbers.RemoveRange(Numbers.Where(n => !other.Numbers.TryGetValue(n.Key, out int number) || number != n.Value).Select(n => n.Key));
		return new IteratorFacts(Assigned.Intersect(other.Assigned), numbers, stack.MoveToImmutable());
	}

	/// <summary>
	/// Whether both know the same.
	/// </summary>
	public bool IsSameAs(IteratorFacts other)
	{
		return Assigned.SetEquals(other.Assigned)
			&& Stack.SequenceEqual(other.Stack)
			&& Numbers.Count == other.Numbers.Count
			&& Numbers.All(n => other.Numbers.TryGetValue(n.Key, out int number) && number == n.Value);
	}
}
