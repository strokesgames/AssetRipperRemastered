using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Http;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The parameters of a request of the scene viewer. Every one that is wrong throws a <see cref="ViewerRequestException"/>.
/// </summary>
/// <param name="query">The parameters as they came.</param>
/// <param name="game">The game that was loaded when the request came.</param>
internal sealed class SceneViewerRequest(IQueryCollection query, ViewerGame game)
{
	public const string PathParameter = "Path";
	public const string RootParameter = "Root";
	public const string SelectParameter = "Select";
	public const string TokenParameter = "Token";
	public const string ChunkParameter = "Chunk";
	public const string IdsParameter = "Ids";
	public const string SizeParameter = "Size";
	public const string FormatsParameter = "Formats";
	public const string IndexParameter = "Index";
	public const string AssetParameter = "Asset";
	public const string WholeParameter = "Whole";

	/// <summary>
	/// The most textures in one answer.
	/// </summary>
	public const int MaxTextures = 64;
	private const int MinSize = 16;
	private const int MaxSize = 16384;

	/// <summary>
	/// The scene or prefab that a request is about.
	/// </summary>
	/// <param name="Scene">The scene, or null for a prefab.</param>
	/// <param name="Root">The object at the top of the prefab, or null for a scene.</param>
	/// <param name="Name">The name for people.</param>
	/// <param name="Query">The part of the address that means the same place again.</param>
	public readonly record struct Place(SceneDefinition? Scene, IGameObject? Root, string Name, string Query);

	/// <summary>
	/// Finds the scene or prefab.
	/// </summary>
	public Place GetPlace()
	{
		if (query.TryGetValue(PathParameter, out string? pathJson))
		{
			ScenePath path = Parse(PathParameter, pathJson, ScenePath.FromJson);
			if (!game.Bundle.TryGetCollection(path.FirstCollection, out AssetCollection? collection) || !collection.IsScene)
			{
				throw NotFound("This scene is not in the loaded game.");
			}
			return new Place(collection.Scene, null, collection.Scene.Name, SceneViewerLink.GetQuery(path));
		}
		if (query.TryGetValue(RootParameter, out string? rootJson))
		{
			AssetPath path = Parse(RootParameter, rootJson, AssetPath.FromJson);
			if (!game.Bundle.TryGetAsset(path, out IUnityObjectBase? asset) || asset is not IGameObject gameObject)
			{
				throw NotFound("This object is not in the loaded game.");
			}
			IGameObject root = ViewerGame.FindRoot(gameObject);
			return new Place(null, root, root.Name, SceneViewerLink.GetQuery(path));
		}
		throw Wrong($"The address needs a {PathParameter} or a {RootParameter}.");
	}

	/// <summary>
	/// Builds the scene, or takes the one that is there.
	/// </summary>
	public Task<ViewerScene> GetSceneAsync()
	{
		Place place = GetPlace();
		return place.Scene is not null ? game.GetSceneAsync(place.Scene) : game.GetPrefabAsync(place.Root!);
	}

	/// <summary>
	/// Finds the scene that the browser has. The numbers of objects, meshes and textures are only right for this one.
	/// </summary>
	public ViewerScene GetOpenScene()
	{
		string token = GetText(TokenParameter);
		return game.FindScene(token) ?? throw new ViewerRequestException(StatusCodes.Status410Gone, "This scene is not loaded anymore.");
	}

	/// <summary>
	/// The asset to select, as it can stand in an address, or an empty string.
	/// </summary>
	public string GetSelect()
	{
		return query.TryGetValue(SelectParameter, out string? json) ? Parse(SelectParameter, json, AssetPath.FromJson).ToJson() : "";
	}

	/// <summary>
	/// The number of an object, from <see cref="IndexParameter"/> or <see cref="AssetParameter"/>.
	/// </summary>
	public int GetObject(ViewerScene scene)
	{
		if (!query.TryGetValue(AssetParameter, out string? json))
		{
			return GetNumber(IndexParameter, scene.Objects.Count, "object");
		}
		IUnityObjectBase? asset = game.Bundle.TryGetAsset(Parse(AssetParameter, json, AssetPath.FromJson));
		int index = scene.IndexOf(asset as IGameObject ?? (asset as IComponent)?.GameObject_C2P);
		return index >= 0 ? index : throw NotFound("This asset is not on an object of the scene.");
	}

	/// <summary>
	/// The numbers of the meshes in the wanted chunk.
	/// </summary>
	public IReadOnlyList<int> GetChunk(ViewerScene scene)
	{
		return scene.Chunks[GetNumber(ChunkParameter, scene.Chunks.Count, "chunk")];
	}

	/// <summary>
	/// The numbers of the wanted textures.
	/// </summary>
	public int[] GetTextures(ViewerScene scene)
	{
		string[] ids = GetText(IdsParameter).Split(',');
		if (ids.Length > MaxTextures)
		{
			throw Wrong($"{IdsParameter} has more than {MaxTextures} numbers.");
		}
		return ids.Select(id => ParseNumber(IdsParameter, id, scene.Textures.Count, "texture")).ToArray();
	}

	/// <summary>
	/// The most pixels of the longer side of a texture.
	/// </summary>
	public int GetSize()
	{
		return int.TryParse(GetText(SizeParameter), NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size is >= MinSize and <= MaxSize && BitOperations.IsPow2(size)
			? size
			: throw Wrong($"{SizeParameter} has to be a power of two from {MinSize} to {MaxSize}.");
	}

	/// <summary>
	/// The texture formats that the browser can read. Without the parameter there are none.
	/// </summary>
	public BlockFormats GetFormats()
	{
		BlockFormats result = BlockFormats.None;
		if (query.TryGetValue(FormatsParameter, out string? formats))
		{
			foreach (string format in formats.Split(',', StringSplitOptions.RemoveEmptyEntries))
			{
				result |= format switch
				{
					"s3tc" => BlockFormats.S3tc,
					"rgtc" => BlockFormats.Rgtc,
					"bptc" => BlockFormats.Bptc,
					_ => throw Wrong($"{FormatsParameter} can have s3tc, rgtc and bptc."),
				};
			}
		}
		return result;
	}

	/// <summary>
	/// Whether to save the object at the top with everything, and not only the chosen one.
	/// </summary>
	public bool GetWhole()
	{
		return query.TryGetValue(WholeParameter, out string? whole) && whole switch
		{
			"0" => false,
			"1" => true,
			_ => throw Wrong($"{WholeParameter} has to be 0 or 1."),
		};
	}

	/// <summary>
	/// The script in <see cref="PathParameter"/>.
	/// </summary>
	public IMonoScript GetScript()
	{
		AssetPath path = Parse(PathParameter, GetText(PathParameter), AssetPath.FromJson);
		return game.Bundle.TryGetAsset(path) as IMonoScript ?? throw NotFound("This script is not in the loaded game.");
	}

	private string GetText(string name)
	{
		return query.TryGetValue(name, out string? value) && value.Length > 0 ? value : throw Wrong($"The address needs {name}.");
	}

	private int GetNumber(string name, int count, string kind)
	{
		return ParseNumber(name, GetText(name), count, kind);
	}

	private static int ParseNumber(string name, string text, int count, string kind)
	{
		if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
		{
			throw Wrong($"{name} is not a number.");
		}
		return number < count ? number : throw NotFound($"The scene has no {kind} {number}.");
	}

	private static T Parse<T>(string name, string json, Func<string, T> parse)
	{
		try
		{
			return parse(json);
		}
		catch (JsonException)
		{
			throw Wrong($"{name} is not a path.");
		}
	}

	private static ViewerRequestException Wrong(string message)
	{
		return new(StatusCodes.Status400BadRequest, message);
	}

	private static ViewerRequestException NotFound(string message)
	{
		return new(StatusCodes.Status404NotFound, message);
	}
}
