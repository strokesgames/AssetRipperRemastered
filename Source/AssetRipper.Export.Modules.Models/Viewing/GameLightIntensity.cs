using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.SourceGenerated.Classes.ClassID_30;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// How the built-in pipeline of a game calculates the intensity of its lights.
/// </summary>
internal static class GameLightIntensity
{
	private static readonly ConditionalWeakTable<Bundle, StrongBox<bool>> Games = new();

	/// <summary>
	/// Whether the game that an asset belongs to multiplies the light of a lamp with its intensity. Otherwise it multiplies the stored color.
	/// </summary>
	/// <param name="asset">Any asset of the game.</param>
	public static bool IsLinear(IUnityObjectBase asset)
	{
		return Games.GetValue(asset.Collection.Bundle.GetRoot(), Find).Value;
	}

	private static StrongBox<bool> Find(Bundle game)
	{
		IGraphicsSettings? settings = game.FetchAssets().OfType<IGraphicsSettings>().FirstOrDefault();
		return new(settings is not null && settings.Has_LightsUseLinearIntensity() && settings.LightsUseLinearIntensity);
	}
}
