using System.Text.RegularExpressions;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// Derives mesh names from GameObject names.
/// </summary>
/// <remarks>
/// Mesh names are lost during static batching, so the name of the GameObject is used instead.
/// Unity names copies "Name (1)" and instantiated objects "Name(Clone)", so those suffixes are removed.
/// This groups the instances of one original mesh under a single name.
/// </remarks>
public static partial class GameObjectNameCleaner
{
	public static string CleanName(string name)
	{
		string noClones = name.Replace("(Clone)", "", StringComparison.Ordinal).Trim();
		return CopySuffixRegex.Replace(noClones, "").Trim();
	}

	[GeneratedRegex(@"\([0-9]+\)$")]
	private static partial Regex CopySuffixRegex { get; }
}
