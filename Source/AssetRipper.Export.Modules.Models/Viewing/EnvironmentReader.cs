using AssetRipper.Assets;
using AssetRipper.Import.Logging;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_104;
using AssetRipper.SourceGenerated.Classes.ClassID_157;
using AssetRipper.SourceGenerated.Classes.ClassID_20;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Reads the cameras, the light maps, the ambient light and the fog of a scene. The lamps are read by <see cref="LampReader"/>.
/// </summary>
internal static class EnvironmentReader
{
	/// <summary>
	/// The number of the tag <see cref="TagManagerConstants.MainCameraTag"/> in every game.
	/// </summary>
	private const int MainCameraTagNumber = 5;

	/// <summary>
	/// Reads the ambient light and the fog.
	/// </summary>
	/// <param name="assets">All assets of the scene.</param>
	/// <param name="isLinear">Whether the game calculates light in the linear color space.</param>
	public static SceneEnvironment ReadEnvironment(IEnumerable<IUnityObjectBase> assets, bool isLinear)
	{
		if (assets.OfType<IRenderSettings>().FirstOrDefault() is not { } settings)
		{
			return SceneEnvironment.Default;
		}

		SceneFog fog = new(settings.Fog ? settings.FogMode : 0, GetColor(settings.FogColor), settings.FogDensity, settings.LinearFogStart, settings.LinearFogEnd);
		float intensity = settings.Has_AmbientIntensity() ? settings.AmbientIntensity : 1;
		if (settings.AmbientMode == (int)AmbientMode.Skybox && isLinear && settings.Has_AmbientProbe())
		{
			// The three colors of the settings mean nothing here. They are left over from the other modes. The probe is empty when the
			// game was built without the light of its sky, and it is as dark then.
			AmbientProbe probe = new(settings.AmbientProbe);
			return new SceneEnvironment(settings.AmbientMode, ToStoredColor(probe.Sky), ToStoredColor(probe.Equator), ToStoredColor(probe.Ground), intensity, fog);
		}
		if (settings.Has_AmbientSkyColor() && settings.Has_AmbientEquatorColor() && settings.Has_AmbientGroundColor())
		{
			return new SceneEnvironment(settings.AmbientMode, GetColor(settings.AmbientSkyColor), GetColor(settings.AmbientEquatorColor), GetColor(settings.AmbientGroundColor), intensity, fog);
		}

		// Before Unity 5, there was only one color.
		Vector3 color = settings.Has_AmbientLight() ? GetColor(settings.AmbientLight) : SceneEnvironment.Default.Sky;
		return new SceneEnvironment((int)AmbientMode.Flat, color, color, color, 1, fog);
	}

	/// <summary>
	/// Gets the number of the texture for each light map of a scene, or -1.
	/// </summary>
	/// <param name="assets">All assets of the scene.</param>
	/// <param name="materials">Gives the textures their numbers.</param>
	public static IReadOnlyList<int> ReadLightmaps(IEnumerable<IUnityObjectBase> assets, SceneMaterials materials)
	{
		if (assets.OfType<ILightmapSettings>().FirstOrDefault() is not { } settings)
		{
			return [];
		}
		ITexture2D?[] lightmaps = settings.Lightmaps.Select(data => data.Lightmap.TryGetAsset(settings.Collection)).ToArray();
		return ReplaceLightmaps(lightmaps, assets).Select(materials.GetLightmap).ToArray();
	}

	private static IReadOnlyList<ITexture2D?> ReplaceLightmaps(ITexture2D?[] lightmaps, IEnumerable<IUnityObjectBase> assets)
	{
		try
		{
			return RuntimeLightmaps.Replace(lightmaps, assets);
		}
		catch (Exception ex)
		{
			Logger.Warning(LogCategory.General, $"The scene viewer shows the light maps of the scene, because its scripts could not be searched for other ones. {ex.Message}");
			return lightmaps;
		}
	}

	/// <summary>
	/// Reads the cameras that are on. The main camera of the game is the first one, and cameras that draw into a texture are the last.
	/// </summary>
	public static IReadOnlyList<SceneCamera> ReadCameras(SceneWalk walk)
	{
		return Enumerable.Range(0, walk.Count)
			.Where(walk.IsActive)
			.SelectMany(i => walk.Components[i].OfType<ICamera>().Where(static camera => camera.Enabled_C20 != 0).Select(camera => (Object: i, Camera: camera)))
			.OrderByDescending(pair => IsMainCamera(walk.Objects[pair.Object]))
			.ThenBy(static pair => pair.Camera.TargetTexture_C20P is not null)
			.Select(static pair => new SceneCamera(pair.Object, pair.Camera.Field_of_view_C20, pair.Camera.Orthographic_C20, pair.Camera.Orthographic_size_C20))
			.ToArray();
	}

	private static bool IsMainCamera(IGameObject gameObject)
	{
		return gameObject.Tag == MainCameraTagNumber || gameObject.TagString == TagManagerConstants.MainCameraTag;
	}

	/// <summary>
	/// Turns linear light into a color like those that a game stores. The browser turns it back.
	/// </summary>
	private static Vector3 ToStoredColor(Vector3 light)
	{
		return new Vector3(Convert(light.X), Convert(light.Y), Convert(light.Z));

		static float Convert(float value)
		{
			// With an intensity of 0, Unity stores numbers that are none.
			return value > 0 ? MathF.Pow(value, 1 / 2.2f) : 0;
		}
	}

	private static Vector3 GetColor(IColorRGBAf color)
	{
		return new(color.R, color.G, color.B);
	}
}
