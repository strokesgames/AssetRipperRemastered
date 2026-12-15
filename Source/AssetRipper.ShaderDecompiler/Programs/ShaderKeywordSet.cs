namespace AssetRipper.ShaderDecompiler.Programs;

/// <summary>
/// A sorted, duplicate-free set of keyword names that identifies a shader variant.
/// </summary>
public sealed class ShaderKeywordSet : IEquatable<ShaderKeywordSet>
{
	private readonly string key;

	/// <summary>
	/// Creates a set from any keyword sequence. Empty names are ignored.
	/// </summary>
	public ShaderKeywordSet(IEnumerable<string> keywords)
	{
		SortedSet<string> sorted = new(StringComparer.Ordinal);
		foreach (string keyword in keywords)
		{
			if (!string.IsNullOrEmpty(keyword))
			{
				sorted.Add(keyword);
			}
		}
		Keywords = [.. sorted];
		key = string.Join(' ', Keywords);
	}

	/// <summary>
	/// The empty set.
	/// </summary>
	public static ShaderKeywordSet Empty { get; } = new([]);

	/// <summary>
	/// The keywords in ordinal order.
	/// </summary>
	public IReadOnlyList<string> Keywords { get; }

	/// <summary>
	/// The number of keywords.
	/// </summary>
	public int Count => Keywords.Count;

	/// <summary>
	/// Whether every keyword of this set is in <paramref name="other"/>.
	/// </summary>
	public bool IsSubsetOf(ShaderKeywordSet other)
	{
		foreach (string keyword in Keywords)
		{
			if (!other.Contains(keyword))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether the set contains <paramref name="keyword"/>.
	/// </summary>
	public bool Contains(string keyword)
	{
		foreach (string item in Keywords)
		{
			if (string.Equals(item, keyword, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	/// <inheritdoc/>
	public bool Equals(ShaderKeywordSet? other)
	{
		return other is not null && string.Equals(key, other.key, StringComparison.Ordinal);
	}

	/// <inheritdoc/>
	public override bool Equals(object? obj)
	{
		return obj is ShaderKeywordSet other && Equals(other);
	}

	/// <inheritdoc/>
	public override int GetHashCode()
	{
		return StringComparer.Ordinal.GetHashCode(key);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return key.Length == 0 ? "<no keywords>" : key;
	}
}
