using System.Buffers;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Turns the name of an assembly or a class into the name of one file or folder.
/// </summary>
/// <remarks>
/// These names come from the game. With <c>..\</c> in the name of an assembly, a game could choose where on the disk its library lands, for example
/// in another Unity project, whose editor would then run it. All names that are fine stay as they are.
/// </remarks>
internal static class SafeFileName
{
	/// <summary>
	/// The characters that Windows does not allow in a name. Projects are copied between systems, so they count everywhere.
	/// </summary>
	private static readonly SearchValues<char> Forbidden = SearchValues.Create([.. Enumerable.Range(0, ' ').Select(i => (char)i), '/', '\\', ':', '*', '?', '"', '<', '>', '|']);

	/// <summary>
	/// The name, or a similar one that belongs to one file or folder.
	/// </summary>
	public static string Get(string name)
	{
		string safe = name.AsSpan().ContainsAny(Forbidden) ? string.Concat(name.Select(letter => Forbidden.Contains(letter) ? '_' : letter)) : name;
		// Windows cuts off dots and spaces at the end, so "..." could mean another folder.
		return safe.Length == 0 || safe[^1] is '.' or ' ' ? $"{safe}_" : safe;
	}
}
