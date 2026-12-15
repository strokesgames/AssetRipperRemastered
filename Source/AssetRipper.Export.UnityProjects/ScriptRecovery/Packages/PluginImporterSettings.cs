using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Reads the plugin importer settings of a precompiled assembly from its .meta file,
/// to decide whether the assembly's name identifies the package that ships it.
/// </summary>
/// <remarks>
/// The package index attributes a game's assembly to a package when the package ships an assembly with that name,
/// and the export leaves out the game's copy when that package is restored. So the scanner only records assemblies that a player
/// can contain and that come from the package. Packages ship assemblies that no build contains: editor-only libraries such as
/// the Mono.Cecil of com.unity.nuget.mono-cecil, assemblies that only test runs define, and Roslyn analyzers, which no platform loads.
/// Some packages also bundle a third-party library that projects can leave out by defining a symbol, such as the websocket-sharp of
/// com.unity.services.wire. Projects do that when they bring their own build of the library, as games with Photon do,
/// so a game's assembly with that name is no evidence of the package.
/// <para>
/// Only the plugin's own settings decide this. The platforms and define constraints of an assembly definition apply to the scripts
/// it compiles, not to the plugins in its folder: com.unity.collections keeps System.IO.Hashing and System.Runtime.CompilerServices.Unsafe
/// next to its test assembly, enabled for every platform, and players contain them.
/// </para>
/// </remarks>
internal static partial class PluginImporterSettings
{
	/// <summary>
	/// Symbol prefixes of the scripting defines that Unity sets itself, for the editor version, the platform and the scripting backend.
	/// </summary>
	private static readonly string[] UnitySymbolPrefixes = ["UNITY_", "ENABLE_", "PLATFORM_", "NET_", "NETSTANDARD", "CSHARP_", "DEVELOPMENT_BUILD"];

	/// <summary>
	/// Whether a game's assembly with the plugin's name can be attributed to the package that ships the plugin.
	/// </summary>
	/// <param name="meta">The text of the plugin's .meta file, or null if it has none.</param>
	public static bool IdentifiesPackage(string? meta) => CanBeInPlayer(meta) && !CanBeLeftOutByProjects(meta);

	/// <summary>
	/// Whether a player build can contain the plugin.
	/// </summary>
	/// <param name="meta">The text of the plugin's .meta file, or null if it has none.</param>
	/// <returns>
	/// False if the plugin is only defined for test runs, or if only the editor or no platform loads it.
	/// True otherwise, including when the settings cannot be read.
	/// </returns>
	public static bool CanBeInPlayer(string? meta)
	{
		if (meta is null || !meta.Contains("PluginImporter:", StringComparison.Ordinal))
		{
			return true;
		}
		if (ReadDefineConstraints(meta).Contains("UNITY_INCLUDE_TESTS", StringComparer.Ordinal))
		{
			return false;
		}
		bool anyEntry = false;
		foreach (Match match in PlatformEntryRegex().Matches(meta))
		{
			anyEntry = true;
			if (match.Groups["enabled"].Value != "1")
			{
				continue;
			}
			string key = match.Groups["key"].Value.Trim();
			if (!key.StartsWith("Editor:", StringComparison.Ordinal))
			{
				// "Any Platform" or a player platform.
				return true;
			}
		}
		return !anyEntry;
	}

	/// <summary>
	/// Whether a project can leave the plugin out of its build by defining a symbol of its own.
	/// </summary>
	/// <param name="meta">The text of the plugin's .meta file, or null if it has none.</param>
	/// <returns>
	/// True if a define constraint is a single negated symbol that Unity does not set itself, such as '!WIRE_EXCLUDE_WEBSOCKETSHARP'.
	/// A negated Unity symbol, such as '!UNITY_2021_1_OR_NEWER', only limits the plugin to some editor versions or platforms.
	/// </returns>
	public static bool CanBeLeftOutByProjects(string? meta)
	{
		if (meta is null || !meta.Contains("PluginImporter:", StringComparison.Ordinal))
		{
			return false;
		}
		foreach (string constraint in ReadDefineConstraints(meta))
		{
			Match match = NegatedSymbolRegex().Match(constraint);
			if (match.Success && !IsUnitySymbol(match.Groups["symbol"].Value))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsUnitySymbol(string symbol)
	{
		foreach (string prefix in UnitySymbolPrefixes)
		{
			if (symbol.StartsWith(prefix, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The define constraints of the plugin, without list syntax and quotes.
	/// </summary>
	private static List<string> ReadDefineConstraints(string meta)
	{
		List<string> constraints = [];
		Match match = DefineConstraintsRegex().Match(meta);
		if (!match.Success)
		{
			return constraints;
		}
		foreach (string part in match.Groups["value"].Value.Split(['\n', ','], StringSplitOptions.TrimEntries))
		{
			string constraint = part.Trim('[', ']', '\r', ' ', '\t');
			if (constraint.StartsWith('-'))
			{
				constraint = constraint[1..].Trim();
			}
			constraint = constraint.Trim('\'', '"').Trim();
			if (constraint.Length > 0)
			{
				constraints.Add(constraint);
			}
		}
		return constraints;
	}

	/// <summary>
	/// One platform of the platform data: the platform on the line after "first:", and its "enabled" flag.
	/// </summary>
	[GeneratedRegex(@"first:[ \t]*\r?\n[ \t]*(?<key>[^\r\n]*)\r?\n[ \t]*second:[ \t]*\r?\n[ \t]*enabled:[ \t]*(?<enabled>\d)")]
	private static partial Regex PlatformEntryRegex();

	/// <summary>
	/// The define constraints, written inline ("[A, B]") or as a block list of "- A" lines.
	/// </summary>
	[GeneratedRegex(@"^[ \t]*defineConstraints:(?<value>[^\r\n]*(?:\r?\n[ \t]*-[^\r\n]*)*)", RegexOptions.Multiline)]
	private static partial Regex DefineConstraintsRegex();

	/// <summary>
	/// A constraint that is one negated symbol, such as "!WIRE_EXCLUDE_WEBSOCKETSHARP".
	/// </summary>
	[GeneratedRegex(@"^![ \t]*(?<symbol>[A-Za-z_][A-Za-z0-9_]*)$")]
	private static partial Regex NegatedSymbolRegex();
}
