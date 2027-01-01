using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Logging;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_147;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Finds the light maps that a script puts into a scene while the game runs.
/// </summary>
/// <remarks>
/// A game with a day and a night has a light map for each time in a folder of its resources, and a script of the scene knows the
/// name of the folder. What the scene itself has is then only left from the last time that somebody calculated the light, and
/// no player ever sees it. But some scenes look the same at all times. Their script has a light map of its own beside the name of
/// the folder, and then it does not look into the folder.
/// </remarks>
internal static class RuntimeLightmaps
{
	private const char Separator = '/';

	/// <summary>
	/// The part of the renderers with a light map that has to use the same one.
	/// </summary>
	private const double MainShare = 0.9;

	/// <summary>
	/// What games call the light map with the most light, the best one first. A night is not always darker, some are bright blue.
	/// </summary>
	private static readonly string[] NamesOfDay = ["noon", "midday", "day", "daytime", "daylight"];

	/// <summary>
	/// The light maps in the resources of each game, by their folder.
	/// </summary>
	private static readonly ConditionalWeakTable<Bundle, Dictionary<string, ITexture2D[]>> Games = new();

	/// <summary>
	/// Puts the light map that a player sees at day in the place of the one that the scene has.
	/// </summary>
	/// <param name="lightmaps">The light maps of the scene.</param>
	/// <param name="assets">All assets of the scene.</param>
	/// <returns>The light maps in the same order. They are the same ones when it is not clear that there is another one, or which one it is.</returns>
	public static IReadOnlyList<ITexture2D?> Replace(IReadOnlyList<ITexture2D?> lightmaps, IEnumerable<IUnityObjectBase> assets)
	{
		if (lightmaps.FirstOrDefault(static lightmap => lightmap is not null) is not { } first
			|| Games.GetValue(first.Collection.Bundle.GetRoot(), FindFolders) is not { Count: > 0 } folders)
		{
			return lightmaps;
		}

		ScriptTexts texts = new(folders.Keys);
		ILookup<string, IMonoBehaviour> scripts = assets.OfType<IMonoBehaviour>()
			.SelectMany(script => texts.Find(script).Select(folder => (Folder: folder, Script: script)))
			.ToLookup(static pair => pair.Folder, static pair => pair.Script, StringComparer.OrdinalIgnoreCase);
		if (scripts.Count != 1)
		{
			return lightmaps;
		}
		IGrouping<string, IMonoBehaviour> named = scripts.Single();
		if (FindDay(folders[named.Key]) is not { } day || named.Any(HasOwnLightmap))
		{
			return lightmaps;
		}

		if (FindMainLightmap(lightmaps.Count, assets) is not { } place)
		{
			return lightmaps;
		}
		Logger.Info(LogCategory.General, $"The scene viewer shows the light map '{day.Name}' in place of '{lightmaps[place]?.Name}', because a script of the scene names its folder '{named.Key}'.");
		return lightmaps.Select((lightmap, i) => i == place ? day : lightmap).ToArray();
	}

	/// <summary>
	/// Finds the light map that nearly all renderers of the scene use. A script has one light map for each time, so it can only change that one.
	/// </summary>
	/// <param name="count">The number of light maps of the scene.</param>
	/// <param name="assets">All assets of the scene.</param>
	/// <returns>The place in the list, or null when several light maps share the scene.</returns>
	private static int? FindMainLightmap(int count, IEnumerable<IUnityObjectBase> assets)
	{
		int[] uses = new int[count];
		foreach (IRenderer renderer in assets.OfType<IRenderer>())
		{
			int place = renderer.GetLightmapIndex();
			if (place >= 0 && place < count)
			{
				uses[place]++;
			}
		}
		int most = uses.Max();
		return most > 0 && most >= MainShare * uses.Sum() ? uses.AsSpan().IndexOf(most) : null;
	}

	private static bool HasOwnLightmap(IMonoBehaviour script)
	{
		return ScriptReferences.Find(script).OfType<ITexture2D>().Any(IsLightmap);
	}

	private static ITexture2D? FindDay(ITexture2D[] textures)
	{
		return NamesOfDay.Select(name => textures.FirstOrDefault(texture => string.Equals(texture.Name, name, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(static texture => texture is not null);
	}

	private static Dictionary<string, ITexture2D[]> FindFolders(Bundle game)
	{
		if (game.FetchAssets().OfType<IResourceManager>().FirstOrDefault() is not { } resources)
		{
			return [];
		}

		List<(string Folder, ITexture2D Texture)> lightmaps = [];
		foreach (AccessPairBase<Utf8String, IPPtr_Object> pair in resources.Container)
		{
			string path = pair.Key.String;
			int end = path.LastIndexOf(Separator);
			if (end > 0 && pair.Value.TryGetAsset(resources.Collection) is ITexture2D texture && IsLightmap(texture))
			{
				lightmaps.Add((path[..end], texture));
			}
		}
		return lightmaps
			.GroupBy(static pair => pair.Folder, static pair => pair.Texture, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(static group => group.Key, static group => group.ToArray(), StringComparer.OrdinalIgnoreCase);
	}

	private static bool IsLightmap(ITexture2D texture)
	{
		return texture.LightmapFormat_C28E is TextureUsageMode.BakedLightmapRGBM
			or TextureUsageMode.BakedLightmapDoubleLDR
			or TextureUsageMode.BakedLightmapFullHDR;
	}
}
