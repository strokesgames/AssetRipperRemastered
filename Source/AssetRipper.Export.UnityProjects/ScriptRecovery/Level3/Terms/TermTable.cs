using System.Numerics;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// The terms of a <see cref="TermFactory"/>, found by their operation and operands.
/// </summary>
/// <remarks>
/// Most requests are for a term that already exists. The table therefore looks for the parts of a term, so that nothing has to be
/// allocated before it is clear that the term is new.
/// </remarks>
internal sealed class TermTable
{
	private const int InitialSize = 128;
	private const ulong Multiplier = 0x9E3779B97F4A7C15;

	/// <summary>
	/// For each value of the lower bits of a hash code, one more than the position of the last entry with it, or 0.
	/// </summary>
	private int[] buckets;
	private Entry[] entries;

	/// <summary>
	/// The number of terms.
	/// </summary>
	public int Count { get; private set; }

	public TermTable()
	{
		buckets = new int[InitialSize];
		entries = new Entry[InitialSize];
	}

	private TermTable(TermTable other)
	{
		buckets = [.. other.buckets];
		entries = [.. other.entries];
		Count = other.Count;
	}

	/// <summary>
	/// Makes a table that has the terms of now and then goes on by itself.
	/// </summary>
	public TermTable Clone()
	{
		return new TermTable(this);
	}

	/// <summary>
	/// The hash code of a term with the given parts.
	/// </summary>
	public static uint GetHashCode(TermKind kind, int width, UInt128 value, object? tag, ReadOnlySpan<Term> arguments, ReadOnlySpan<UInt128> factors)
	{
		unchecked
		{
			ulong hash = Mix(((ulong)(uint)kind << 32) | (uint)width, value);
			if (tag is not null)
			{
				hash = Mix(hash, (uint)tag.GetHashCode());
			}
			foreach (Term argument in arguments)
			{
				hash = Mix(hash, (uint)argument.Id);
			}
			foreach (UInt128 factor in factors)
			{
				hash = Mix(hash, factor);
			}
			return (uint)(hash ^ (hash >> 32));
		}
	}

	/// <summary>
	/// The term with the given parts, or null if there is none yet.
	/// </summary>
	public Term? Find(uint hash, TermKind kind, int width, UInt128 value, object? tag, ReadOnlySpan<Term> arguments, ReadOnlySpan<UInt128> factors)
	{
		for (int i = buckets[hash & (uint)(buckets.Length - 1)]; i != 0; i = entries[i - 1].Next)
		{
			ref readonly Entry entry = ref entries[i - 1];
			if (entry.Hash == hash && IsSame(entry.Term, kind, width, value, tag, arguments, factors))
			{
				return entry.Term;
			}
		}
		return null;
	}

	/// <summary>
	/// Adds a term that is not in the table yet.
	/// </summary>
	public void Add(uint hash, Term term)
	{
		if (Count == entries.Length)
		{
			Grow();
		}
		ref int bucket = ref buckets[hash & (uint)(buckets.Length - 1)];
		entries[Count] = new Entry(term, hash, bucket);
		bucket = ++Count;
	}

	/// <summary>
	/// Removes all terms but some.
	/// </summary>
	public void KeepOnly(IReadOnlySet<Term> kept)
	{
		Entry[] rest = [.. entries.Take(Count).Where(e => kept.Contains(e.Term))];
		Count = rest.Length;
		entries = rest;
		Resize(int.Max(InitialSize, (int)BitOperations.RoundUpToPowerOf2((uint)Count)));
	}

	private void Grow()
	{
		Resize(entries.Length * 2);
	}

	private void Resize(int size)
	{
		Array.Resize(ref entries, size);
		buckets = new int[size];
		for (int i = 0; i < Count; i++)
		{
			ref int bucket = ref buckets[entries[i].Hash & (uint)(size - 1)];
			entries[i] = new Entry(entries[i].Term, entries[i].Hash, bucket);
			bucket = i + 1;
		}
	}

	private static bool IsSame(Term term, TermKind kind, int width, UInt128 value, object? tag, ReadOnlySpan<Term> arguments, ReadOnlySpan<UInt128> factors)
	{
		if (term.Kind != kind || term.Width != width || term.Value != value || term.Arguments.Length != arguments.Length || !Equals(term.Tag, tag))
		{
			return false;
		}
		ReadOnlySpan<Term> others = term.Arguments.AsSpan();
		for (int i = 0; i < arguments.Length; i++)
		{
			if (!ReferenceEquals(others[i], arguments[i]))
			{
				return false;
			}
		}
		return factors.SequenceEqual(term.Factors.AsSpan());
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static ulong Mix(ulong hash, UInt128 value)
	{
		return Mix(Mix(hash, unchecked((ulong)value)), (ulong)(value >> 64));
	}

	[MethodImpl(MethodImplOptions.AggressiveInlining)]
	private static ulong Mix(ulong hash, ulong value)
	{
		unchecked
		{
			hash = (hash ^ value) * Multiplier;
			return hash ^ (hash >> 32);
		}
	}

	/// <summary>
	/// A term with its hash code and one more than the position of the next entry with the same lower bits, or 0.
	/// </summary>
	private readonly struct Entry
	{
		public Term Term { get; }

		public uint Hash { get; }

		public int Next { get; }

		public Entry(Term term, uint hash, int next)
		{
			Term = term;
			Hash = hash;
			Next = next;
		}
	}
}
