using AssetRipper.Assets;
using AssetRipper.SourceGenerated.Classes.ClassID_1008;
using AssetRipper.SourceGenerated.Classes.ClassID_72;

namespace AssetRipper.Export.UnityProjects.Shaders.Decompilation;

/// <summary>
/// Exports a decompiled compute shader as a <c>.compute</c> source file with a <c>ComputeShaderImporter</c> meta file.
/// </summary>
/// <remarks>
/// Unity imports the file as a compute shader whose main object has the same file ID (7200000) as the asset's own, and the
/// meta file carries the collection's GUID, so scenes, prefabs and assets that reference the compute shader keep working.
/// </remarks>
public sealed class ComputeShaderExportCollection : AssetExportCollection<IComputeShader>
{
	/// <summary>
	/// The extension of compute shader source files.
	/// </summary>
	public const string Extension = "compute";

	/// <summary>
	/// Creates the collection of one compute shader.
	/// </summary>
	public ComputeShaderExportCollection(DecompiledComputeShaderExporter assetExporter, IComputeShader asset) : base(assetExporter, asset)
	{
	}

	/// <inheritdoc/>
	protected override string GetExportExtension(IUnityObjectBase asset)
	{
		return Extension;
	}

	/// <inheritdoc/>
	protected override IUnityObjectBase CreateImporter(IExportContainer container)
	{
		IComputeShaderImporter importer = ComputeShaderImporter.Create(container.File, container.ExportVersion);
		if (importer.Has_AssetBundleName_R() && Asset.AssetBundleName is not null)
		{
			importer.AssetBundleName_R = Asset.AssetBundleName;
		}
		return importer;
	}
}
