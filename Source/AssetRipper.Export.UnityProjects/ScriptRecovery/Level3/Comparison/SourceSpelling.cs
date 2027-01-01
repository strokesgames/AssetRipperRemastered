namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// How the decompiler writes names that C# does not allow.
/// </summary>
internal static class SourceSpelling
{
	/// <summary>
	/// The name that a member has in the source, which is <c>Run_0040Later</c> for <c>Run@Later</c>.
	/// </summary>
	public static string Escape(string name)
	{
		if (name.Length == 0 || (name.All(IsAllowed) && !char.IsDigit(name[0])))
		{
			return name;
		}
		string escaped = string.Concat(name.Select(c => IsAllowed(c) ? c.ToString() : $"_{(int)c:X4}"));
		return char.IsLetter(escaped[0]) || escaped[0] == '_' ? escaped : $"_{escaped}";
	}

	private static bool IsAllowed(char c)
	{
		return c == '_' || char.IsLetterOrDigit(c);
	}
}
