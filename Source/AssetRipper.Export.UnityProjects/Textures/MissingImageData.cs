using AssetRipper.IO.Files.ResourceFiles;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.Textures;

/// <summary>
/// Finds out why the image data of a texture cannot be read, so that the log names the real cause.
/// </summary>
public static class MissingImageData
{
	/// <summary>
	/// Check whether the image data of a texture is missing.
	/// </summary>
	/// <param name="texture">The texture to check.</param>
	/// <param name="reason">The cause, worded to follow "because".</param>
	/// <returns>True if there is no image data to read.</returns>
	public static bool TryGetReason(ITexture2D texture, [NotNullWhen(true)] out string? reason)
	{
		if (!texture.ImageData_C28.IsNullOrEmpty())
		{
			reason = null;
			return false;
		}

		if (texture.StreamData_C28 is null || !texture.StreamData_C28.IsSet())
		{
			reason = $"the game stores no image data for it ({texture.Width_C28}x{texture.Height_C28}, {texture.Format_C28E})";
			return true;
		}

		if (texture.StreamData_C28.CheckIntegrity(texture.Collection))
		{
			reason = null;
			return false;
		}

		string path = texture.StreamData_C28.Path.String;
		ResourceFile? file = texture.Collection.Bundle.ResolveResource(path);
		reason = file is null
			? $"resources file '{path}' hasn't been found"
			: $"resources file '{path}' has {file.Stream.Length} bytes, but its image data is {texture.StreamData_C28.Size} bytes at offset {texture.StreamData_C28.GetOffset()}";
		return true;
	}
}
