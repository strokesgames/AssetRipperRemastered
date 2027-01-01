using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Writes assets as links for the details of an object. It is only good for one answer.
/// </summary>
/// <param name="scene">The scene that the browser shows. Assets of its objects can be selected there.</param>
internal sealed class AssetLinks(ViewerScene scene)
{
	/// <summary>
	/// The browser gets the same length of a name in the list of all objects.
	/// </summary>
	private const int MaxNameLength = 300;

	/// <summary>
	/// The path of a collection has to be searched in lists, and one object can have thousands of links into the same one.
	/// </summary>
	private readonly Dictionary<AssetCollection, CollectionPath> collections = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// Finds the target of a pointer, also when the program could not read it.
	/// </summary>
	/// <param name="collection">The collection with the pointer.</param>
	/// <param name="fileID">The number of the file in the pointer.</param>
	/// <param name="pathID">The number of the asset in the pointer.</param>
	/// <returns>The asset, or null when it is not in the loaded files.</returns>
	public static IUnityObjectBase? Find(AssetCollection collection, int fileID, long pathID)
	{
		return collection.TryGetAsset(fileID, pathID) ?? collection.TryGetAsset<NullObject>(fileID, pathID);
	}

	/// <summary>
	/// The name of the class that somebody who works with Unity expects, which is the one of the script for a script.
	/// </summary>
	public static string GetClassName(IUnityObjectBase asset)
	{
		return asset is IMonoBehaviour { ScriptP: { } script } && script.ClassName_R.String is { Length: > 0 } name ? Shorten(name) : asset.ClassName;
	}

	/// <summary>
	/// The path of an asset, for an address.
	/// </summary>
	public AssetPath GetPath(IUnityObjectBase asset)
	{
		if (!collections.TryGetValue(asset.Collection, out CollectionPath path))
		{
			path = asset.Collection.GetPath();
			collections.Add(asset.Collection, path);
		}
		return new AssetPath(path, asset.PathID);
	}

	/// <summary>
	/// The address of the page of an asset.
	/// </summary>
	public string GetUrl(IUnityObjectBase asset)
	{
		return AssetAPI.GetViewUrl(GetPath(asset));
	}

	/// <summary>
	/// Writes a link as a JSON object. A component has the name of its object, because it has none itself.
	/// </summary>
	public void Write(Utf8JsonWriter writer, IUnityObjectBase asset)
	{
		IGameObject? gameObject = asset as IGameObject ?? (asset as IComponent)?.GameObject_C2P;
		writer.WriteStartObject();
		writer.WriteString("name"u8, Shorten(gameObject is null ? asset.GetBestName() : gameObject.Name.String));
		writer.WriteString("class"u8, GetClassName(asset));
		writer.WriteString("url"u8, GetUrl(asset));
		int index = scene.IndexOf(gameObject);
		if (index >= 0)
		{
			writer.WriteNumber("object"u8, index);
		}
		writer.WriteEndObject();
	}

	/// <summary>
	/// Cuts names that nobody can read anyway. Games can have names with millions of characters.
	/// </summary>
	public static string Shorten(string name)
	{
		return Shorten(name, MaxNameLength);
	}

	/// <summary>
	/// Cuts a text, but not in the middle of a character that has two halves.
	/// </summary>
	public static string Shorten(string text, int length)
	{
		if (text.Length <= length)
		{
			return text;
		}
		return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
	}
}
