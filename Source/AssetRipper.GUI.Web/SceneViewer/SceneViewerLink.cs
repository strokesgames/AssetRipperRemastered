using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The addresses of the viewer page, for other pages.
/// </summary>
internal static class SceneViewerLink
{
	/// <summary>
	/// The address of a scene.
	/// </summary>
	public static string GetUrl(SceneDefinition scene)
	{
		return GetUrl((ScenePath)scene.Collections[0].GetPath());
	}

	/// <summary>
	/// The address of a scene.
	/// </summary>
	public static string GetUrl(ScenePath path)
	{
		return $"{SceneViewerEndpoints.Urls.View}?{GetQuery(path)}";
	}

	/// <summary>
	/// The address of a prefab.
	/// </summary>
	/// <param name="root">The path of any of its objects.</param>
	public static string GetUrl(AssetPath root)
	{
		return $"{SceneViewerEndpoints.Urls.View}?{GetQuery(root)}";
	}

	/// <summary>
	/// The part of an address that says which scene is meant.
	/// </summary>
	public static string GetQuery(ScenePath path)
	{
		return $"{SceneViewerRequest.PathParameter}={path.ToJson().ToUrl()}";
	}

	/// <summary>
	/// The part of an address that says which prefab is meant.
	/// </summary>
	public static string GetQuery(AssetPath root)
	{
		return $"{SceneViewerRequest.RootParameter}={root.ToJson().ToUrl()}";
	}

	/// <summary>
	/// The address that opens the scene or prefab of an asset and selects its object.
	/// </summary>
	/// <param name="asset">Any asset.</param>
	/// <param name="path">The path of the asset.</param>
	/// <param name="url">The address.</param>
	/// <returns>False when the asset is not an object or on one.</returns>
	public static bool TryGetUrl(IUnityObjectBase asset, AssetPath path, [NotNullWhen(true)] out string? url)
	{
		IGameObject? gameObject = asset as IGameObject ?? (asset as IComponent)?.GameObject_C2P;
		if (gameObject is null)
		{
			url = null;
			return false;
		}

		string place = asset.MainAsset is SceneHierarchyObject hierarchy ? GetUrl(hierarchy.Scene) : GetUrl(gameObject.GetPath());
		url = $"{place}&{SceneViewerRequest.SelectParameter}={path.ToJson().ToUrl()}";
		return true;
	}

	/// <summary>
	/// Writes a button to the viewer.
	/// </summary>
	/// <param name="writer">The page.</param>
	/// <param name="url">The address.</param>
	/// <param name="text">The text on it.</param>
	/// <param name="class">The style.</param>
	public static void Write(TextWriter writer, string url, string text, string @class = "btn btn-dark")
	{
		// The writer escapes texts, but not attributes.
		new A(writer).WithClass(@class).WithHref(url.ToHtml()).Close(text);
	}
}
