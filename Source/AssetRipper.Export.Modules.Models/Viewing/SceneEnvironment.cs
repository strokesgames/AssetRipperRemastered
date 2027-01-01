using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// A light that is on.
/// </summary>
/// <param name="Object">The number of its object.</param>
/// <param name="Type">directional, point or spot.</param>
/// <param name="Color">The color as stored in the game.</param>
/// <param name="Intensity">The factor for the color.</param>
/// <param name="Range">How far it reaches.</param>
/// <param name="Angles">The outer and inner angle of a spot light in degrees.</param>
/// <param name="IsBaked">Whether objects with a light map already have it in there.</param>
internal sealed record class SceneLight(int Object, string Type, Vector3 Color, float Intensity, float Range, Vector2 Angles, bool IsBaked);

/// <summary>
/// A camera that is on.
/// </summary>
/// <param name="Object">The number of its object.</param>
/// <param name="FieldOfView">The vertical angle in degrees.</param>
/// <param name="IsOrthographic">Whether far things are as large as near ones.</param>
/// <param name="Size">Half the height of the view of an orthographic camera.</param>
internal sealed record class SceneCamera(int Object, float FieldOfView, bool IsOrthographic, float Size);

/// <summary>
/// The fog of a scene.
/// </summary>
/// <param name="Mode">0 off, 1 linear, 2 exponential, 3 exponential squared.</param>
/// <param name="Color">The color as stored in the game.</param>
/// <param name="Density">How thick the exponential fog is.</param>
/// <param name="Start">Where the linear fog starts.</param>
/// <param name="End">Where the linear fog hides everything.</param>
internal sealed record class SceneFog(int Mode, Vector3 Color, float Density, float Start, float End);

/// <summary>
/// The light from everywhere and the fog.
/// </summary>
/// <param name="AmbientMode">A number of Unity's AmbientMode.</param>
/// <param name="Sky">The color from above, and the only one when the light is the same everywhere.</param>
/// <param name="Equator">The color from the side.</param>
/// <param name="Ground">The color from below.</param>
/// <param name="AmbientIntensity">The factor for the light of the sky box.</param>
/// <param name="Fog">The fog.</param>
internal sealed record class SceneEnvironment(int AmbientMode, Vector3 Sky, Vector3 Equator, Vector3 Ground, float AmbientIntensity, SceneFog Fog)
{
	/// <summary>
	/// What a prefab gets, and a scene without its own settings.
	/// </summary>
	public static SceneEnvironment Default { get; } = new(3, new Vector3(0.2f), new Vector3(0.2f), new Vector3(0.2f), 1, new SceneFog(0, new Vector3(0.5f), 0.01f, 0, 300));
}
