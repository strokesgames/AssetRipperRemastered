using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.XrSettings;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;
using BuildTarget = AssetRipper.IO.Files.BuildTarget;

namespace AssetRipper.Export.Tests.XrSettings;

/// <summary>
/// Tests for the choice of the settings that are written in the format of a VR package.
/// </summary>
internal class XrSettingsFinderTests
{
	private const string Management = "com.unity.xr.management";
	private const string OpenXr = "com.unity.xr.openxr";

	[Test]
	[Arguments("4.4.0", "4.6.1", true)]
	[Arguments("4.4.0", "4.8.0", false)]
	[Arguments("4.8.0", "4.0.1", false)]
	public async Task HighestRequiredVersionOfThePackageDecides(string version, string requiredVersion, bool found)
	{
		// The Package Manager installs the higher one of the two.
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Quest");
		XrSettingsFinder finder = new(game.Bundle, CreatePlan(
			Restore(Management, version, "Unity.XR.Management"),
			Restore(OpenXr, "1.16.1", "Unity.XR.OpenXR", (Management, requiredVersion))));

		await Assert.That(finder.Find(PerBuildTargetFormat.General) is not null).IsEqualTo(found);
	}

	[Test]
	public async Task VersionThatIsLeftToThePackageManagerIsReadFromTheOtherPackages()
	{
		VrGame game = new(BuildTarget.Android);
		game.AddGeneralSettings("Quest");
		PackageDecision management = Restore(Management, "4.8.0", "Unity.XR.Management") with { InManifest = false };

		XrSettingsFinder alone = new(game.Bundle, CreatePlan(management));
		XrSettingsFinder required = new(game.Bundle, CreatePlan(management, Restore(OpenXr, "1.16.1", "Unity.XR.OpenXR", (Management, "4.4.0"))));

		using (Assert.Multiple())
		{
			await Assert.That(alone.Find(PerBuildTargetFormat.General)).IsNull().Because("nothing says which version is installed");
			await Assert.That(required.Find(PerBuildTargetFormat.General)).IsNotNull();
		}
	}

	[Test]
	[Arguments("1.2.8", false)]
	[Arguments("1.16.1", true)]
	[Arguments("1.20.0", false)]
	public async Task OpenXrSettingsNeedAKnownVersion(string version, bool found)
	{
		VrGame game = new(BuildTarget.Android);
		game.Add("Unity.XR.OpenXR", VrGame.OpenXrNamespace, "OpenXRSettings", "Android", ("features", (IMonoBehaviour[])[]));
		XrSettingsFinder finder = new(game.Bundle, CreatePlan(Restore(OpenXr, version, "Unity.XR.OpenXR")));

		await Assert.That(finder.Find(PerBuildTargetFormat.OpenXr) is not null).IsEqualTo(found);
	}

	[Test]
	[Arguments(BuildTarget.Android, BuildTargetGroup.Android)]
	[Arguments(BuildTarget.iOS, BuildTargetGroup.iOS)]
	[Arguments(BuildTarget.StandaloneWin64Player, BuildTargetGroup.Standalone)]
	[Arguments(BuildTarget.StandaloneLinux64, BuildTargetGroup.Standalone)]
	[Arguments(BuildTarget.StandaloneOSXUniversal, BuildTargetGroup.Standalone)]
	[Arguments(BuildTarget.MetroPlayerX64, BuildTargetGroup.WSA)]
	[Arguments(BuildTarget.WebGL, BuildTargetGroup.WebGL)]
	public async Task SettingsBelongToThePlatformOfTheGame(BuildTarget target, BuildTargetGroup platform)
	{
		VrGame game = new(target);
		game.AddGeneralSettings("Quest");
		XrSettingsFinder finder = new(game.Bundle, CreatePlan(Restore(Management, "4.6.1", "Unity.XR.Management")));

		await Assert.That(finder.Find(PerBuildTargetFormat.General)?.Platform).IsEqualTo(platform);
	}

	[Test]
	public async Task SettingsOfAPlatformWithoutAKnownGroupAreNotFound()
	{
		VrGame game = new(BuildTarget.PS5);
		game.AddGeneralSettings("Console");
		XrSettingsFinder finder = new(game.Bundle, CreatePlan(Restore(Management, "4.6.1", "Unity.XR.Management")));

		await Assert.That(finder.Find(PerBuildTargetFormat.General)).IsNull();
	}

	[Test]
	public async Task ComponentIsNeverMovedIntoTheFile()
	{
		// A component belongs to its scene or prefab, whatever its script is called.
		VrGame game = new(BuildTarget.Android);
		(IMonoBehaviour settings, IMonoBehaviour manager, _) = game.AddGeneralSettings("Quest");
		IGameObject gameObject = game.Assets.CreateGameObject();
		manager.GameObjectP = gameObject;
		XrSettingsFinder finder = new(game.Bundle, CreatePlan(Restore(Management, "4.6.1", "Unity.XR.Management")));

		await Assert.That(manager.IsComponentOnGameObject()).IsTrue();
		await Assert.That(finder.Find(PerBuildTargetFormat.General)).IsNull();
		settings.GameObjectP = gameObject;
		await Assert.That(new XrSettingsFinder(game.Bundle, CreatePlan(Restore(Management, "4.6.1", "Unity.XR.Management"))).Find(PerBuildTargetFormat.General)).IsNull();
	}

	private static PackageRestorationPlan CreatePlan(params PackageDecision[] decisions)
	{
		return new PackageRestorationPlan(decisions, []);
	}

	private static PackageDecision Restore(string package, string version, string assembly, params (string Name, string Version)[] dependencies)
	{
		return new PackageDecision
		{
			PackageName = package,
			Assemblies = [assembly],
			Version = version,
			Restored = true,
			Dependencies = dependencies.ToDictionary(d => d.Name, d => d.Version, StringComparer.Ordinal),
			Reason = "Test",
		};
	}
}
