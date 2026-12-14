using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Reads the script recovery report that a Unity project export writes to <c>AuxiliaryFiles/ScriptRecovery</c>.
/// </summary>
/// <remarks>
/// The JSON report holds the counts, packages and recovery statistics; the list of missing script references is only in
/// the Markdown report, so it is read from its table.
/// </remarks>
internal static class RecoveryReportFile
{
	private const string MissingHeading = "### Missing script references";

	/// <summary>
	/// The path of the JSON report in an export.
	/// </summary>
	public static string GetJsonPath(string exportRoot) => Path.Join(exportRoot, "AuxiliaryFiles", "ScriptRecovery", "ScriptRecoveryReport.json");

	/// <summary>
	/// The path of the Markdown report in an export.
	/// </summary>
	public static string GetMarkdownPath(string exportRoot) => Path.Join(exportRoot, "AuxiliaryFiles", "ScriptRecovery", "ScriptRecoveryReport.md");

	/// <summary>
	/// Parses the JSON report, or returns null if the export has none or it is not valid JSON.
	/// </summary>
	public static JsonDocument? TryRead(string exportRoot)
	{
		string path = GetJsonPath(exportRoot);
		if (!File.Exists(path))
		{
			return null;
		}
		try
		{
			return JsonDocument.Parse(File.ReadAllBytes(path));
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// Reads the missing script references from the Markdown report's table.
	/// </summary>
	public static List<MissingReference> ReadMissing(string exportRoot)
	{
		string path = GetMarkdownPath(exportRoot);
		return File.Exists(path) ? ParseMissing(File.ReadAllLines(path)) : [];
	}

	/// <summary>
	/// Parses the rows of the missing script references table.
	/// </summary>
	internal static List<MissingReference> ParseMissing(IReadOnlyList<string> lines)
	{
		List<MissingReference> result = [];
		int start = -1;
		for (int i = 0; i < lines.Count; i++)
		{
			if (lines[i].StartsWith(MissingHeading, StringComparison.Ordinal))
			{
				start = i + 1;
				break;
			}
		}
		if (start < 0)
		{
			return result;
		}
		for (int i = start; i < lines.Count; i++)
		{
			string line = lines[i].Trim();
			if (line.Length == 0)
			{
				if (result.Count > 0)
				{
					break;
				}
				continue;
			}
			if (line.StartsWith('#'))
			{
				break;
			}
			if (!line.StartsWith('|') || line.StartsWith("| Asset |", StringComparison.Ordinal) || line.StartsWith("|---", StringComparison.Ordinal) || line.StartsWith("| ...", StringComparison.Ordinal))
			{
				continue;
			}
			string[] cells = line.Trim('|').Split('|');
			if (cells.Length >= 6)
			{
				result.Add(new MissingReference(cells[0].Trim(), cells[1].Trim(), cells[2].Trim(), cells[3].Trim(), cells[4].Trim(), string.Join('|', cells[5..]).Trim()));
			}
		}
		return result;
	}
}

/// <summary>
/// A MonoBehaviour whose script reference does not resolve in the exported project.
/// </summary>
/// <param name="AssetPath">The scene, prefab or asset file.</param>
/// <param name="GameObjectPath">The GameObject's path in the hierarchy.</param>
/// <param name="Guid">The referenced GUID.</param>
/// <param name="FileId">The referenced fileID.</param>
/// <param name="Script">The script the GUID was computed for, or "unknown".</param>
/// <param name="Reason">Why it is missing.</param>
internal sealed record MissingReference(string AssetPath, string GameObjectPath, string Guid, string FileId, string Script, string Reason);
