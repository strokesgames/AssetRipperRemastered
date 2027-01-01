using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_850595691;

namespace AssetRipper.SourceGenerated.Extensions.Tests;

/// <summary>
/// The lighting settings that a build does not have, so they get the values Unity gives new settings.
/// </summary>
internal class LightingSettingsTests
{
	[Test]
	[Arguments("6000.6.0f1")]
	[Arguments("6000.7.0a4")]
	public async Task LightSamplingIsNotLeftAtZero(string version)
	{
		ILightingSettings settings = CreateLightingSettings(version);

		settings.ConvertToEditorFormat();

		using (Assert.Multiple())
		{
			await Assert.That(settings.Has_LightGridMaxCells()).IsTrue();
			await Assert.That(settings.DirectLightSamplingMode).IsEqualTo(2);
			await Assert.That(settings.DirectRISCandidateCount).IsEqualTo(4);
			await Assert.That(settings.IndirectLightSamplingMode).IsEqualTo(1);
			await Assert.That(settings.IndirectRISCandidateCount).IsEqualTo(1);
			await Assert.That(settings.LightAccelerationStructure).IsEqualTo(0);
			await Assert.That(settings.LightGridMaxCells).IsEqualTo(262144);
			await Assert.That(settings.DirectEmissiveSamplingMode).IsEqualTo(2);
			await Assert.That(settings.IndirectEmissiveSamplingMode).IsEqualTo(2);
		}
	}

	[Test]
	[Arguments("2022.3.62f3")]
	[Arguments("6000.0.79f1")]
	[Arguments("6000.5.3f1")]
	public async Task EarlierVersionsHaveNoLightSampling(string version)
	{
		ILightingSettings settings = CreateLightingSettings(version);

		settings.ConvertToEditorFormat();

		using (Assert.Multiple())
		{
			await Assert.That(settings.Has_LightGridMaxCells()).IsFalse();
			await Assert.That(settings.Has_DirectLightSamplingMode()).IsFalse();
			await Assert.That(settings.BakeResolution).IsEqualTo(40f).Because("the other settings are converted as before");
		}
	}

	private static ILightingSettings CreateLightingSettings(string version)
	{
		return AssetCreator.CreateCollection(UnityVersion.Parse(version)).CreateLightingSettings();
	}
}
