using AssetRipper.SourceGenerated.Classes.ClassID_108;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.LightBakingOutput;
using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Reads the lights of a scene.
/// </summary>
/// <param name="walk">The objects of the scene.</param>
/// <param name="layers">One bit for each layer that has something to light.</param>
/// <param name="isBuiltInPipeline">Whether the game has no other render pipeline.</param>
/// <param name="isIntensityLinear">Whether the built-in pipeline multiplies the light, and not the stored color, with the intensity.</param>
internal sealed class LampReader(SceneWalk walk, uint layers, bool isBuiltInPipeline, bool isIntensityLinear)
{
	/// <summary>
	/// The power that turns light into a color as it is stored, and the browser turns it back.
	/// </summary>
	private const float ToStored = 1 / 2.2f;

	/// <summary>
	/// Reads the lights that are on. Area lights are left out, because they only exist in light maps, and so are lights that
	/// reach none of the layers.
	/// </summary>
	public IReadOnlyList<SceneLight> Read()
	{
		List<SceneLight> result = [];
		for (int i = 0; i < walk.Count; i++)
		{
			if (!walk.IsActive(i))
			{
				continue;
			}
			foreach (ILight light in walk.Components[i].OfType<ILight>())
			{
				if (light.Enabled != 0 && GetTypeName(light) is { } type && (light.CullingMask.Bits & layers) != 0)
				{
					result.Add(new SceneLight(i, type, GetColor(light), GetIntensity(light), light.Range, new Vector2(light.SpotAngle, GetInnerSpotAngle(light)), IsBaked(light)));
				}
			}
		}
		return result;
	}

	/// <summary>
	/// The color as the game stores it, together with the one of the temperature.
	/// </summary>
	private Vector3 GetColor(ILight light)
	{
		Vector3 color = new(light.Color.R, light.Color.G, light.Color.B);
		// The built-in pipeline only looks at the temperature when it calculates with linear intensities. The others always do.
		if (!light.Has_UseColorTemperature() || !light.UseColorTemperature || (isBuiltInPipeline && !isIntensityLinear))
		{
			return color;
		}
		Vector3 warmth = GetWarmth(light.ColorTemperature);
		return color * new Vector3(MathF.Pow(warmth.X, ToStored), MathF.Pow(warmth.Y, ToStored), MathF.Pow(warmth.Z, ToStored));
	}

	private float GetIntensity(ILight light)
	{
		// The browser turns the product of color and intensity into light for this pipeline.
		return isBuiltInPipeline && isIntensityLinear && light.Intensity > 0 ? MathF.Pow(light.Intensity, ToStored) : light.Intensity;
	}

	/// <summary>
	/// The light of something that glows, with 1 for the strongest of its three colors.
	/// </summary>
	/// <remarks>
	/// The place on the color chart comes from Krystek, "An algorithm to calculate correlated colour temperature" (1985). Every channel is
	/// within 0.035 of the numbers that Unity 2022.3 gives.
	/// </remarks>
	/// <param name="kelvin">The temperature.</param>
	internal static Vector3 GetWarmth(float kelvin)
	{
		float t = float.IsFinite(kelvin) ? float.Clamp(kelvin, 1000, 40000) : 6500;
		float u = (0.860117757f + 1.54118254e-4f * t + 1.28641212e-7f * t * t) / (1 + 8.42420235e-4f * t + 7.08145163e-7f * t * t);
		float v = (0.317398726f + 4.22806245e-5f * t + 4.20481691e-8f * t * t) / (1 - 2.89741816e-5f * t + 1.61456053e-7f * t * t);
		float x = 3 * u / (2 * u - 8 * v + 4);
		float y = 2 * v / (2 * u - 8 * v + 4);
		Vector3 xyz = new(x / y, 1, (1 - x - y) / y);
		Vector3 color = new(
			Vector3.Dot(xyz, new Vector3(3.2406f, -1.5372f, -0.4986f)),
			Vector3.Dot(xyz, new Vector3(-0.9689f, 1.8758f, 0.0415f)),
			Vector3.Dot(xyz, new Vector3(0.0557f, -0.2040f, 1.0570f)));
		return Vector3.Max(color, Vector3.Zero) / float.Max(color.X, float.Max(color.Y, color.Z));
	}

	private static string? GetTypeName(ILight light)
	{
		return light.TypeE switch
		{
			LightType_0.Directional => "directional",
			LightType_0.Point => "point",
			LightType_0.Spot or LightType_0.Pyramid => "spot",
			_ => null,
		};
	}

	/// <remarks>
	/// Older versions calculate the inner angle from the outer one.
	/// </remarks>
	private static float GetInnerSpotAngle(ILight light)
	{
		return light.Has_InnerSpotAngle()
			? light.InnerSpotAngle
			: float.RadiansToDegrees(2 * MathF.Atan(MathF.Tan(float.DegreesToRadians(light.SpotAngle) / 2) * 46 / 64));
	}

	/// <summary>
	/// Whether the light maps have everything that a light does for objects that use them.
	/// </summary>
	private static bool IsBaked(ILight light)
	{
		if (light.Has_BakingOutput() && light.BakingOutput is { } output && output.Has_LightmapBakeMode())
		{
			return (!output.Has_IsBaked() || output.IsBaked) && (LightmapBakeType)output.LightmapBakeMode.LightmapBakeType switch
			{
				LightmapBakeType.Baked => true,
				LightmapBakeType.Mixed => output.LightmapBakeMode.MixedLightingMode == (int)MixedLightingMode.Subtractive,
				_ => false,
			};
		}
		return light.GetLightmapping() == LightmappingMode.Baked && (!light.Has_ActuallyLightmapped() || light.ActuallyLightmapped);
	}
}
