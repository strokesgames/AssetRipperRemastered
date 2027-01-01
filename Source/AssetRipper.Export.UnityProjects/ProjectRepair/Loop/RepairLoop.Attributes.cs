using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

partial class RepairLoop
{
	private const string AttributeRepair = "AssemblyAttribute";

	/// <summary>
	/// All characters that end a line in C#.
	/// </summary>
	private static readonly char[] LineEnds = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

	/// <summary>
	/// What the lines of the export begin with in the file with the attributes of an assembly.
	/// </summary>
	private static readonly string[] AttributeLines = ["[assembly:", "[module:", "using ", "//"];

	/// <summary>
	/// Turns lines with errors into comments in the file that has the attributes of the assembly. No type belongs to it, so there is no syntax tree.
	/// </summary>
	/// <remarks>
	/// The export writes one attribute in each line and nothing else. A file with anything else has code that somebody added, and is left alone.
	/// </remarks>
	private bool RemoveAssemblyAttributes(string assembly)
	{
		bool changed = false;
		foreach (IGrouping<string, CompilerMessage> errors in Assemblies.GetErrors(assembly)
			.Where(error => IsScript(error.File) && sources.Open(assembly, error.File!).State is ScriptFileState.AssemblyAttributes)
			.GroupBy(error => error.File!, StringComparer.Ordinal)
			.ToList())
		{
			List<ScriptChange> made = [];
			string text = files.ReadText(errors.Key);
			if (!text.Split(LineEnds, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).All(line => AttributeLines.Any(start => line.StartsWith(start, StringComparison.Ordinal))))
			{
				foreignFiles.Add(errors.Key);
				continue;
			}
			// From the last line to the first, so that the numbers stay right.
			foreach (IGrouping<int, CompilerMessage> line in errors.GroupBy(error => error.Line).OrderByDescending(line => line.Key))
			{
				CompilerMessage error = line.First();
				if (GetLineStart(text, line.Key) is { } start && !text.AsSpan(start).TrimStart().StartsWith("//"))
				{
					int end = text.IndexOfAny(LineEnds, start);
					string attribute = (end < 0 ? text[start..] : text[start..end]).Trim();
					string reason = string.Join(' ', error.Text.Split(LineEnds));
					text = text.Insert(start, $"// The project does not compile with this line: {error.Code}: {reason}{Environment.NewLine}// ");
					made.Add(new ScriptChange(Rounds, assembly, errors.Key, new PlaceKey(errors.Key, new PlaceMark(), null), error, AttributeRepair, RepairLevel.Part, RepairEffect.RemovesPart,
						$"The attribute was turned into a comment: {attribute}", null, new HashSet<int>(), new HashSet<int>(), new HashSet<string>(), "No other repair knows the attributes of a whole assembly."));
				}
			}
			if (made.Count > 0)
			{
				FileHistory history = GetHistory(errors.Key, assembly, null);
				history.Keep(Rounds, history.Save());
				history.Update(text);
				Store(history);
				changes.Add(made);
				changed = true;
			}
		}
		return changed;
	}

	/// <returns>The position of the first character of a line, or null if there are not so many lines.</returns>
	private static int? GetLineStart(string text, int line)
	{
		int position = 0;
		for (int i = 1; i < line; i++)
		{
			int end = text.IndexOfAny(LineEnds, position);
			if (end < 0)
			{
				return null;
			}
			position = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
		}
		return position;
	}
}
