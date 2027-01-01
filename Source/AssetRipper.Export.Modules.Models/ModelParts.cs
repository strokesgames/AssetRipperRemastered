using AssetRipper.Export.Modules.Textures;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_43;

namespace AssetRipper.Export.Modules.Models;

/// <summary>
/// Leaves a mesh or a texture that cannot be converted out of a model, so that the rest of the scene or prefab is still exported.
/// </summary>
/// <remarks>
/// Many models can use the same mesh or texture, so each of them is reported once in an export.
/// </remarks>
internal static class ModelParts
{
	private static SkipStep AddingMesh { get; } = new("could not be added to a model file", "The objects that use it are exported without it.");
	private static SkipStep ConvertingTexture { get; } = new("could not be converted for a model file", "The materials that use it are exported without it.");

	/// <summary>
	/// Runs an action that adds a mesh to a model as its last step.
	/// </summary>
	/// <param name="mesh">The mesh.</param>
	/// <param name="skipped">Receives a mesh that is left out. When null, it is the report of the export.</param>
	/// <param name="add">The action.</param>
	public static void Add(IMesh mesh, SkipReport? skipped, Action add)
	{
		try
		{
			add();
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			(skipped ?? SkipReport.ForExport(mesh)).AddOnce(mesh, AddingMesh, ex);
		}
	}

	/// <summary>
	/// Decodes a texture.
	/// </summary>
	/// <param name="texture">The texture.</param>
	/// <param name="skipped">Receives a texture that is left out. When null, it is the report of the export.</param>
	/// <param name="bitmap">The picture.</param>
	/// <returns>False when the texture cannot be decoded.</returns>
	public static bool TryConvertToBitmap(ITexture2D texture, SkipReport? skipped, out DirectBitmap bitmap)
	{
		try
		{
			return TextureConverter.TryConvertToBitmap(texture, out bitmap);
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			(skipped ?? SkipReport.ForExport(texture)).AddOnce(texture, ConvertingTexture, ex);
			bitmap = DirectBitmap.Empty;
			return false;
		}
	}
}
