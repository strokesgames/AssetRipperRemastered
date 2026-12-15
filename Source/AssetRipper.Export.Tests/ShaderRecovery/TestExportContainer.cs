using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.IO.Files;
using AssetRipper.Primitives;

namespace AssetRipper.Export.Tests.ShaderRecovery;

/// <summary>
/// An export container that only knows its collection and project version, for calling an exporter directly.
/// </summary>
internal sealed class TestExportContainer : IExportContainer
{
	public TestExportContainer(AssetCollection file, UnityVersion exportVersion)
	{
		File = file;
		ExportVersion = exportVersion;
	}

	public AssetCollection File { get; }

	public UnityVersion ExportVersion { get; }

	public long GetExportID(IUnityObjectBase asset)
	{
		throw new NotSupportedException();
	}

	public AssetType ToExportType(Type type)
	{
		throw new NotSupportedException();
	}

	public MetaPtr CreateExportPointer(IUnityObjectBase asset)
	{
		throw new NotSupportedException();
	}

	public UnityGuid ScenePathToGUID(string name)
	{
		throw new NotSupportedException();
	}

	public bool IsSceneDuplicate(int sceneID)
	{
		throw new NotSupportedException();
	}
}
