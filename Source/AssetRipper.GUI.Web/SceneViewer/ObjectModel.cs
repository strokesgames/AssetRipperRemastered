using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.IO.Files;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Saves one object of a scene as a GLB file.
/// </summary>
internal static class ObjectModel
{
	private const int MaxNameLength = 100;

	/// <summary>
	/// Writes the file.
	/// </summary>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	/// <param name="whole">Whether to write the object at the top with skeletons and animations, and not this one as the viewer shows it.</param>
	/// <param name="file">An empty temporary file. It stays open.</param>
	/// <param name="note">Something to know about the file, or null.</param>
	/// <param name="error">Why there is no file, or null.</param>
	/// <returns>False when there is no file.</returns>
	public static bool TryWrite(ViewerScene scene, int index, bool whole, FileStream file, out string? note, [NotNullWhen(false)] out string? error)
	{
		return whole
			? ObjectModelWriter.TryWriteWhole(scene, index, file, out note, out error)
			: ObjectModelWriter.TryWrite(scene, index, file, out note, out error);
	}

	/// <summary>
	/// Makes the name of the download from the name of the object, which can be empty or have millions of characters.
	/// </summary>
	public static string GetFileName(string name)
	{
		string shortName = name.Length > MaxNameLength ? name[..MaxNameLength] : name;
		return string.IsNullOrWhiteSpace(shortName) ? "Object.glb" : $"{FileSystem.FixInvalidFileNameCharacters(shortName)}.glb";
	}
}
