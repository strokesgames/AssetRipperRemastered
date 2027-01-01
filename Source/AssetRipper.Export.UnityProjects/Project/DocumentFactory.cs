using AssetRipper.Assets;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.Yaml;

namespace AssetRipper.Export.UnityProjects.Project;

/// <summary>
/// Creates the YAML documents of a file, and leaves out the components that cannot be written.
/// </summary>
/// <remarks>
/// Without this, one component takes its whole scene or prefab with it. Unity removes a component that is missing in the file from its
/// game object. Any other asset holds the file together, so an exception for it still ends the export of the file.
/// </remarks>
/// <param name="container">The assets of the project.</param>
/// <param name="report">Whether a component that is left out is reported.</param>
internal sealed class DocumentFactory(IExportContainer container, bool report)
{
	private static SkipStep Writing { get; } = new("could not be written", "Its game object is exported without it.");

	private readonly ProjectYamlWalker walker = new(container);

	/// <summary>
	/// Creates the document of an asset.
	/// </summary>
	/// <returns>The document, or null if the asset is left out.</returns>
	public YamlDocument? TryCreate(IUnityObjectBase asset)
	{
		try
		{
			return walker.ExportYamlDocument(asset);
		}
		catch (Exception ex) when (asset is IComponent component and not ITransform && component.GameObject_C2P is not null && SkippableFailure.IsSkippable(ex))
		{
			if (report)
			{
				SkipReport.ForExport(asset).Add(asset, Writing, ex);
			}
			return null;
		}
	}
}
