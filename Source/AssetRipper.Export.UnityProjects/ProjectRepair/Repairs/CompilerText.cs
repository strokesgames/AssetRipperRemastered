using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Reads what the messages of the compiler name.
/// </summary>
internal static partial class CompilerText
{
	/// <summary>
	/// The parts of a message that are in quotes, such as names of types and members.
	/// </summary>
	public static IReadOnlyList<string> GetNames(string message)
	{
		return [.. Quoted.Matches(message).Select(match => match.Groups[1].Value)];
	}

	/// <summary>
	/// The assembly that a message such as <c>You must add a reference to assembly 'Mono.Security, Version=4.0.0.0'</c> asks for, or null.
	/// </summary>
	public static string? GetAssembly(string message)
	{
		return Assembly.Match(message) is { Success: true } match ? match.Groups[1].Value : null;
	}

	/// <summary>
	/// The identifiers in the name of a type, such as <c>Pair</c>, <c>T</c> and <c>U</c> in <c>Pair&lt;T, U&gt;</c>.
	/// </summary>
	public static IReadOnlySet<string> GetIdentifiers(string name)
	{
		return Identifier.Matches(name).Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
	}

	/// <summary>
	/// Whether two names of types mean the same type, whatever its type arguments are. Some messages also have the namespace.
	/// </summary>
	/// <param name="name">The name from a message.</param>
	/// <param name="type">The name without a namespace.</param>
	public static bool IsSameType(string name, string type)
	{
		string first = RemoveTypeArguments(name);
		string second = RemoveTypeArguments(type);
		return string.Equals(first, second, StringComparison.Ordinal) || first.EndsWith($".{second}", StringComparison.Ordinal);
	}

	private static string RemoveTypeArguments(string name)
	{
		int depth = 0;
		return string.Concat(name.Where(letter =>
		{
			depth += letter is '<' ? 1 : 0;
			bool isOutside = depth == 0;
			depth -= letter is '>' ? 1 : 0;
			return isOutside;
		}));
	}

	[GeneratedRegex("'([^']+)'")]
	private static partial Regex Quoted { get; }

	[GeneratedRegex("assembly '([^',]+)")]
	private static partial Regex Assembly { get; }

	[GeneratedRegex(@"\w+")]
	private static partial Regex Identifier { get; }
}
