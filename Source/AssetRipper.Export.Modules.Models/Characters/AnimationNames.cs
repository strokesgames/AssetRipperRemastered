using System.Text;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The names of the animations in one file.
/// </summary>
/// <remarks>
/// SharpGLTF joins tracks with the same name into one animation, so two characters that share a clip, or two clips that share a
/// name, need different names. Blender cuts names after 63 bytes, so they also have to differ before that. The clip comes
/// first because it is what tells the animations of one character apart.
/// </remarks>
/// <param name="severalObjects">Whether more than one object of the file is animated. If not, the clip alone is the name.</param>
internal sealed class AnimationNames(bool severalObjects)
{
	/// <summary>
	/// The longest name that Blender keeps, in bytes of UTF-8.
	/// </summary>
	public const int MaxByteCount = 63;

	private const string Unnamed = "Clip";

	private readonly HashSet<string> used = new(StringComparer.Ordinal);
	private readonly Dictionary<string, int> lastNumbers = new(StringComparer.Ordinal);

	/// <summary>
	/// Makes a new name for one clip of one object. Call this once for each such pair.
	/// </summary>
	public string Add(string clipName, string objectName)
	{
		string fullName = clipName.Length == 0 ? Unnamed : clipName;
		if (severalObjects)
		{
			fullName = $"{fullName}|{objectName}";
		}

		string name = Cut(fullName, MaxByteCount);
		int number = lastNumbers.GetValueOrDefault(name, 1);
		string result = name;
		while (!used.Add(result))
		{
			number++;
			string suffix = $" ({number})";
			result = Cut(fullName, MaxByteCount - suffix.Length) + suffix;
		}
		lastNumbers[name] = number;
		return result;
	}

	/// <summary>
	/// Cuts a name to a number of bytes, but never in the middle of a character.
	/// </summary>
	private static string Cut(string name, int maxByteCount)
	{
		int byteCount = 0;
		int length = 0;
		foreach (Rune rune in name.EnumerateRunes())
		{
			byteCount += rune.Utf8SequenceLength;
			if (byteCount > maxByteCount)
			{
				return name[..length];
			}
			length += rune.Utf16SequenceLength;
		}
		return name;
	}
}
