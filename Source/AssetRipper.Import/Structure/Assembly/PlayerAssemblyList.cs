using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Platforms;
using System.Text.Json;

namespace AssetRipper.Import.Structure.Assembly;

/// <summary>
/// The assemblies that a player registers when it starts, from the <c>ScriptingAssemblies.json</c> in its data folder.
/// </summary>
/// <remarks>
/// Unity writes the file since 2020.2. It has the engine assemblies and those that belong to the project: scripts, packages and
/// plugins, whatever their name is. The class library is not in it. So an assembly of the player that is missing here did not come
/// from the project.
/// </remarks>
public sealed class PlayerAssemblyList
{
	public const string FileName = "ScriptingAssemblies.json";

	private const string AssemblyExtension = ".dll";

	private static SkipStep Reading { get; } = new("could not be read", "Libraries that the Unity editor has itself may be exported as part of the project.");

	/// <summary>
	/// The type Unity gives the engine assemblies. Those of the project have type 16.
	/// </summary>
	private const int EngineType = 2;

	private readonly HashSet<string> engineAssemblies = new(StringComparer.Ordinal);
	private readonly HashSet<string> projectAssemblies = new(StringComparer.Ordinal);

	private PlayerAssemblyList()
	{
	}

	/// <summary>
	/// Whether an assembly is a part of the engine.
	/// </summary>
	public bool IsEngineAssembly(string assemblyName)
	{
		return engineAssemblies.Contains(assemblyName);
	}

	/// <summary>
	/// Whether an assembly belongs to the project the player was built from.
	/// </summary>
	public bool IsProjectAssembly(string assemblyName)
	{
		return projectAssemblies.Contains(assemblyName);
	}

	/// <summary>
	/// Reads the list of a player.
	/// </summary>
	/// <param name="gameStructure">The files of the player.</param>
	/// <param name="skipped">Receives a list that is not readable.</param>
	/// <returns>The list, or null if the player has none or it is not readable.</returns>
	public static PlayerAssemblyList? TryRead(PlatformGameStructure gameStructure, SkipReport skipped)
	{
		foreach (string dataPath in gameStructure.DataPaths)
		{
			string path = gameStructure.FileSystem.Path.Join(dataPath, FileName);
			if (!gameStructure.FileSystem.File.Exists(path))
			{
				continue;
			}
			try
			{
				return Parse(gameStructure.FileSystem.File.ReadAllText(path));
			}
			catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
			{
				skipped.Add(new SkippedItem($"File '{FileName}'", null, Reading, ex.Message), ex);
			}
		}
		return null;
	}

	/// <summary>
	/// Parses the content of the file: an array with the file names and one with their types.
	/// </summary>
	public static PlayerAssemblyList Parse(string json)
	{
		using JsonDocument document = JsonDocument.Parse(json);
		string[] names = document.RootElement.GetProperty("names").EnumerateArray().Select(n => n.GetString() ?? "").ToArray();
		int[] types = document.RootElement.GetProperty("types").EnumerateArray().Select(t => t.GetInt32()).ToArray();
		if (names.Length != types.Length)
		{
			throw new FormatException($"It has {names.Length} names but {types.Length} types.");
		}

		PlayerAssemblyList result = new();
		for (int i = 0; i < names.Length; i++)
		{
			string name = names[i].EndsWith(AssemblyExtension, StringComparison.OrdinalIgnoreCase) ? names[i][..^AssemblyExtension.Length] : names[i];
			(types[i] == EngineType ? result.engineAssemblies : result.projectAssemblies).Add(name);
		}
		return result;
	}
}
