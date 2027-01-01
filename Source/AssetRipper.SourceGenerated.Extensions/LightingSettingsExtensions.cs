using AssetRipper.SourceGenerated.Classes.ClassID_850595691;

namespace AssetRipper.SourceGenerated.Extensions;

/// <summary>
/// The lighting settings that Unity 6000.6 added for the choice of lights while baking.
/// </summary>
public static class LightingSettingsExtensions
{
	/// <summary>
	/// Sets the light sampling settings to the values Unity gives new lighting settings.
	/// </summary>
	/// <remarks>
	/// Only the editor has these fields, so a build says nothing about them. Left at 0, they would ask for 0 light candidates and a
	/// light grid of 0 cells. The values are from 7000.0.0a23, because no editor of 6000.6 or 6000.7 was available. Earlier versions
	/// do not have the fields, and setting them does nothing there.
	/// </remarks>
	public static void SetLightSamplingToDefault(this ILightingSettings settings)
	{
		settings.DirectLightSamplingMode = 2;
		settings.DirectRISCandidateCount = 4;
		settings.IndirectLightSamplingMode = 1;
		settings.IndirectRISCandidateCount = 1;
		settings.LightAccelerationStructure = 0;
		settings.LightGridMaxCells = 262144;
		settings.DirectEmissiveSamplingMode = 2;
		settings.IndirectEmissiveSamplingMode = 2;
	}
}
