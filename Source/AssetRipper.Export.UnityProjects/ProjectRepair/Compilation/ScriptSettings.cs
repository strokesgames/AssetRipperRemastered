using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// What <c>ProjectSettings.asset</c> says about scripts.
/// </summary>
/// <param name="UsesNetFramework">Whether the class library is the one of the .NET Framework instead of .NET Standard.</param>
/// <param name="AllowsUnsafeCode">Whether the assemblies without a definition may have unsafe code.</param>
internal readonly partial record struct ScriptSettings(bool UsesNetFramework, bool AllowsUnsafeCode)
{
	/// <summary>
	/// <c>ApiCompatibilityLevel.NET_Standard_2_0</c> and its later names. All others are kinds of the .NET Framework.
	/// </summary>
	private const string NetStandard = "6";

	/// <summary>
	/// What a project without settings gets, which is the default of Unity for new projects.
	/// </summary>
	public static ScriptSettings Default => new(false, false);

	/// <summary>
	/// Reads the settings.
	/// </summary>
	/// <param name="text">The content of the file.</param>
	public static ScriptSettings Read(string text)
	{
		Match level = StandaloneLevel.Match(text);
		if (!level.Success)
		{
			level = GeneralLevel.Match(text);
		}
		return new ScriptSettings(!level.Success || level.Groups[1].Value != NetStandard, UnsafeCode.IsMatch(text));
	}

	[GeneratedRegex(@"^  apiCompatibilityLevel: (\d+)\r?$", RegexOptions.Multiline)]
	private static partial Regex GeneralLevel { get; }

	/// <summary>
	/// The level of a platform wins over the general one. A project that Unity opens for the first time is one for a desktop computer.
	/// </summary>
	[GeneratedRegex(@"^  apiCompatibilityLevelPerPlatform:\r?\n(?:    .*\n)*?    Standalone: (\d+)\r?$", RegexOptions.Multiline)]
	private static partial Regex StandaloneLevel { get; }

	[GeneratedRegex(@"^  allowUnsafeCode: 1\r?$", RegexOptions.Multiline)]
	private static partial Regex UnsafeCode { get; }
}
