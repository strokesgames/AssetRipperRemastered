using AssetRipper.Import.Skipping;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;

namespace AssetRipper.Export.Modules.Models;

public static class GlbWriter
{
	public static bool TryWrite(SceneBuilder sceneBuilder, Stream stream, [NotNullWhen(false)] out string? errorMessage)
	{
		return TryWrite(sceneBuilder, null, stream, out errorMessage);
	}

	/// <param name="sceneBuilder">The content of the file.</param>
	/// <param name="finish">Makes the last changes to the finished model before it is written.</param>
	/// <param name="stream">The file.</param>
	/// <param name="errorMessage">Why the file could not be written.</param>
	internal static bool TryWrite(SceneBuilder sceneBuilder, Action<ModelRoot>? finish, Stream stream, [NotNullWhen(false)] out string? errorMessage)
	{
		// Setting MergeBuffers to false doesn't actually do anything because SharpGLTF changes it back to true.
		try
		{
			SceneBuilderSchema2Settings builderSettings = SceneBuilderSchema2Settings.Default with
			{
				AllowArmatureDuplicatedNames = true,
			};
			ModelRoot model = sceneBuilder.ToGltf2(builderSettings);
			finish?.Invoke(model);
			model.WriteGLB(stream);
			errorMessage = null;
			return true;
		}
		catch (InvalidOperationException ex) when (ex.Message is "Can't merge a buffer larger than 2Gb")
		{
			errorMessage = "Model was too large to export as GLB.";
			return false;
		}
		catch (ArgumentException ex) when (ex.Message is "the combined size of all the meshes exceeds the maximum capacity of the buffers, try disabling Buffers merging")
		{
			errorMessage = "Model was too large to export as GLB.";
			return false;
		}
		catch (OutOfMemoryException)
		{
			errorMessage = "Could not allocate enough contiguous memory to export the model as GLB.";
			return false;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			errorMessage = $"An unexpected error occurred while exporting the model as GLB:\n{ex}";
			return false;
		}
	}
}
