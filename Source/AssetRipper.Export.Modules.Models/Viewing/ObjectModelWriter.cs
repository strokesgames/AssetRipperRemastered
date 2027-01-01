using AssetRipper.Export.Modules.Models.Characters;
using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Saves one object of a scene and everything below it as the scene viewer shows it.
/// </summary>
/// <remarks>
/// The place of every vertex in the file is its place in the scene minus the place of the object, and mirrored like in every GLB file.
/// So the object has its real size and rotation, also when they come from its parents. Characters are in the pose of the scene and have
/// no skeleton. Objects that are off in the game are in the file as well, because the viewer shows them while their parent is selected.
/// </remarks>
public static class ObjectModelWriter
{
	/// <summary>
	/// The deepest hierarchy that <see cref="LargeStack"/> surely has room for. No real game comes close.
	/// </summary>
	internal const int MaxDepth = 1000;

	private const string TooDeep = "The objects are nested too deeply for a file.";
	private const string Nothing = "This object has nothing that can be saved.";

	/// <summary>
	/// Writes an object as the viewer shows it.
	/// </summary>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	/// <param name="stream">The file. It stays open.</param>
	/// <param name="note">What is not in the file, or null.</param>
	/// <param name="error">Why there is no file, or null.</param>
	/// <returns>False when there is no file.</returns>
	public static bool TryWrite(ViewerScene scene, int index, Stream stream, out string? note, [NotNullWhen(false)] out string? error)
	{
		(error, note) = LargeStack.Run(() => (Write(scene, index, stream, out string? text), text));
		return error is null;
	}

	/// <summary>
	/// Writes the object at the top of an object with everything below it, with skeletons and animations.
	/// </summary>
	/// <remarks>
	/// This is the file that an export makes for a prefab. When it does not work, or when there are only sprites, the file is the same as from <see cref="TryWrite"/>.
	/// </remarks>
	/// <param name="scene">The scene.</param>
	/// <param name="index">The number of the object.</param>
	/// <param name="stream">The empty file. It stays open.</param>
	/// <param name="note">What is not in the file, or null.</param>
	/// <param name="error">Why there is no file, or null.</param>
	/// <returns>False when there is no file.</returns>
	public static bool TryWriteWhole(ViewerScene scene, int index, Stream stream, out string? note, [NotNullWhen(false)] out string? error)
	{
		(error, note) = LargeStack.Run(() => (WriteWhole(scene, index, stream, out string? text), text));
		return error is null;
	}

	private static string? Write(ViewerScene scene, int index, Stream stream, out string? note)
	{
		note = null;
		if (GetDepths(scene, index).Max() > MaxDepth)
		{
			return TooDeep;
		}

		ObjectModelBuilder builder = new(scene, index);
		if (builder.IsEmpty)
		{
			return builder.HasUnreadableMeshes ? "The meshes of this object could not be read." : Nothing;
		}
		if (!GlbWriter.TryWrite(builder.Content, stream, out string? message))
		{
			Logger.Error(LogCategory.Export, $"The object '{scene.Objects[index].Name}' could not be saved. {message}");
			// Everything after the first line is for the log.
			return message.Contains('\n') ? "The file could not be made. The log of the program has the details." : message;
		}
		note = builder.GetNote();
		return null;
	}

	private static string? WriteWhole(ViewerScene scene, int index, Stream stream, out string? note)
	{
		note = null;
		index = scene.GetRoot(index);
		int[] depths = GetDepths(scene, index);
		if (depths.Max() > MaxDepth)
		{
			return TooDeep;
		}

		GeometrySource[] meshes = new SceneDescriptionReader(scene).GetInstances()
			.Where(instance => depths[instance.Object] > 0)
			.Select(instance => scene.Meshes[instance.Mesh])
			.ToArray();
		bool[] areSprites = meshes.Where(static mesh => mesh is not TextGeometry).Select(static mesh => mesh is SpriteGeometry).ToArray();
		if (areSprites.Length == 0)
		{
			return Nothing;
		}
		// The files of an export have no sprites, so for a 2D game there would be only empty objects in it.
		bool hasOnlySprites = areSprites.All(static isSprite => isSprite);
		SkipReport skipped = new(LogCategory.Export);
		if (!hasOnlySprites && CharacterModelExporter.TryExport(scene.Objects[index], stream, skipped, out int damagedCharacters))
		{
			List<string> sentences = [];
			int missing = skipped.Count + damagedCharacters;
			if (missing > 0)
			{
				sentences.Add(missing == 1 ? "One mesh or texture could not be read and is missing." : $"{missing} meshes or textures could not be read and are missing.");
			}
			if (areSprites.Any(static isSprite => isSprite))
			{
				sentences.Add("The sprites are not in this file. They are there when the object is saved without skeletons.");
			}
			if (meshes.Any(static mesh => mesh is TextGeometry))
			{
				sentences.Add("The texts are not in this file.");
			}
			note = sentences.Count > 0 ? string.Join(' ', sentences) : null;
			return null;
		}

		stream.SetLength(0);
		if (Write(scene, index, stream, out note) is { } error)
		{
			return error;
		}
		string reason = hasOnlySprites
			? "Sprites are saved without their animations."
			: "The skeletons and animations could not be saved. The characters have the pose of the scene.";
		note = $"{reason} {note}".TrimEnd();
		return null;
	}

	/// <summary>
	/// The level of an object and of everything below it, counted from 1 at the top of the scene. All other objects have 0.
	/// </summary>
	private static int[] GetDepths(ViewerScene scene, int index)
	{
		int[] depths = new int[scene.Objects.Count];
		depths[index] = 1;
		for (int i = scene.Parents[index]; i >= 0; i = scene.Parents[i])
		{
			depths[index]++;
		}
		for (int i = index + 1; i < depths.Length; i++)
		{
			if (scene.Parents[i] >= index && depths[scene.Parents[i]] > 0)
			{
				depths[i] = depths[scene.Parents[i]] + 1;
			}
		}
		return depths;
	}
}
