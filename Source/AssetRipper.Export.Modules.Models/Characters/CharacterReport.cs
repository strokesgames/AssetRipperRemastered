using AssetRipper.Import.Logging;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Collects what a file does not have as it is in the game, and writes one line for each kind and reason to the log.
/// </summary>
internal sealed class CharacterReport
{
	/// <summary>
	/// The reason for something that is damaged.
	/// </summary>
	public const string ErrorReason = "of an error";

	private const int MaxNameCount = 5;

	private readonly Dictionary<(CharacterFinding Finding, string Reason), List<string>> names = new();

	/// <param name="finding">What happened.</param>
	/// <param name="name">The object or clip that it happened to.</param>
	/// <param name="reason">Why it happened, as the end of a sentence that starts with "because". The same cause always has the same text.</param>
	public void Add(CharacterFinding finding, string name, string reason)
	{
		if (!names.TryGetValue((finding, reason), out List<string>? list))
		{
			list = [];
			names.Add((finding, reason), list);
		}
		list.Add(name);
	}

	/// <summary>
	/// How often something happened, for all reasons together.
	/// </summary>
	public int GetCount(CharacterFinding finding) => names.Where(pair => pair.Key.Finding == finding).Sum(pair => pair.Value.Count);

	/// <summary>
	/// How often something happened for one reason.
	/// </summary>
	public int GetCount(CharacterFinding finding, string reason) => names.TryGetValue((finding, reason), out List<string>? list) ? list.Count : 0;

	/// <summary>
	/// One line for each kind and reason, with the number and a few names.
	/// </summary>
	public IEnumerable<string> GetLines()
	{
		return names
			.OrderBy(pair => pair.Key.Finding)
			.ThenByDescending(pair => pair.Value.Count)
			.Select(pair => $"{Describe(pair.Key.Finding, pair.Value.Count)} because {pair.Key.Reason}: {ListNames(pair.Value)}");
	}

	/// <param name="modelName">The name of the file.</param>
	public void Log(string modelName)
	{
		foreach (string line in GetLines())
		{
			Logger.Info(LogCategory.Export, $"'{modelName}': {line}");
		}
	}

	private static string Describe(CharacterFinding finding, int count)
	{
		return finding switch
		{
			CharacterFinding.RigidMesh => count == 1 ? "1 skinned mesh has no skeleton" : $"{count} skinned meshes have no skeleton",
			CharacterFinding.IncompleteSkeleton => count == 1 ? "1 skinned mesh has an incomplete skeleton" : $"{count} skinned meshes have an incomplete skeleton",
			CharacterFinding.LeftOutMesh => count == 1 ? "1 skinned mesh is left out" : $"{count} skinned meshes are left out",
			CharacterFinding.HiddenMesh => count == 1 ? "1 skinned mesh is marked as hidden" : $"{count} skinned meshes are marked as hidden",
			CharacterFinding.LeftOutBlendShapes => count == 1 ? "1 skinned mesh lacks blend shapes" : $"{count} skinned meshes lack blend shapes",
			CharacterFinding.LeftOutClip => count == 1 ? "1 clip is left out" : $"{count} clips are left out",
			CharacterFinding.LeftOutRootMotion => count == 1 ? "1 clip has no root motion" : $"{count} clips have no root motion",
			CharacterFinding.SharedClips => count == 1 ? "1 animated object has no animations of its own" : $"{count} animated objects have no animations of their own",
			CharacterFinding.StillObject => count == 1 ? "1 animated object stands still" : $"{count} animated objects stand still",
			CharacterFinding.StillMesh => count == 1 ? "1 skinned mesh stands still" : $"{count} skinned meshes stand still",
			_ => throw new ArgumentOutOfRangeException(nameof(finding), finding, null),
		};
	}

	/// <summary>
	/// A few of the names, each one once, because many objects of a scene can have the same name.
	/// </summary>
	private static string ListNames(List<string> list)
	{
		string[] different = list.Distinct(StringComparer.Ordinal).ToArray();
		string shown = string.Join(", ", different.Take(MaxNameCount));
		return different.Length > MaxNameCount ? $"{shown} and {different.Length - MaxNameCount} more" : shown;
	}
}
