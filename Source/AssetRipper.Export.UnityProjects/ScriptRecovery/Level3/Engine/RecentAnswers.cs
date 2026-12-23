using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Remembers the answers that somebody has asked for lately.
/// </summary>
/// <remarks>
/// A large game has so many functions that it takes hundreds of megabytes to keep everything about them, and whoever needs one again
/// mostly does so soon. The answers are in two halves. When the newer half is full, it takes the place of the older one, and what was
/// only in that is forgotten. The same question must always have the same answer, so that nobody can tell the difference. Safe to share
/// between threads.
/// </remarks>
internal sealed class RecentAnswers<TKey, TValue>
	where TKey : notnull
	where TValue : class?
{
	private readonly Lock exchange = new();
	private readonly int capacity;
	private volatile Half newer;
	private volatile Half older;

	/// <param name="capacity">The number of answers in one half.</param>
	public RecentAnswers(int capacity)
	{
		this.capacity = capacity;
		newer = new Half(capacity);
		older = new Half(0);
	}

	/// <summary>
	/// Whether the answer to a question is still known.
	/// </summary>
	public bool TryGet(TKey key, [MaybeNullWhen(false)] out TValue answer)
	{
		if (newer.Answers.TryGetValue(key, out answer))
		{
			return true;
		}
		if (older.Answers.TryGetValue(key, out answer))
		{
			answer = Add(key, answer);
			return true;
		}
		return false;
	}

	/// <summary>
	/// Notes an answer, unless there is one already.
	/// </summary>
	/// <returns>The one that is known now.</returns>
	public TValue Add(TKey key, TValue answer)
	{
		Half half = newer;
		TValue known = half.Answers.GetOrAdd(key, answer);
		if (ReferenceEquals(known, answer))
		{
			Count(half);
		}
		return known;
	}

	private void Count(Half half)
	{
		if (Interlocked.Increment(ref half.Count) <= capacity)
		{
			return;
		}
		lock (exchange)
		{
			if (newer == half)
			{
				older = half;
				newer = new Half(capacity);
			}
		}
	}

	private sealed class Half
	{
		public ConcurrentDictionary<TKey, TValue> Answers { get; }

		public int Count;

		public Half(int capacity)
		{
			// All threads have to wait whenever it grows, so it has its final size from the start.
			Answers = new ConcurrentDictionary<TKey, TValue>(Environment.ProcessorCount, capacity);
		}
	}
}
