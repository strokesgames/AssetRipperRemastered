using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Reads which platforms load a precompiled assembly, from the plugin importer settings in its .meta file.
/// </summary>
/// <remarks>
/// Packages ship assemblies that no build contains: editor-only libraries such as the Mono.Cecil of com.unity.nuget.mono-cecil,
/// test libraries such as the System.IO.Hashing that com.unity.collections keeps in its test folder, and Roslyn analyzers,
/// which no platform loads. A game that contains an assembly with such a name got it from somewhere else.
/// </remarks>
internal static partial class PluginImporterSettings
{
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
		if (HasTestDefineConstraint(meta))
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

	private static bool HasTestDefineConstraint(string meta)
	{
		Match match = DefineConstraintsRegex().Match(meta);
		return match.Success && match.Groups["value"].Value.Contains("UNITY_INCLUDE_TESTS", StringComparison.Ordinal);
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
}
