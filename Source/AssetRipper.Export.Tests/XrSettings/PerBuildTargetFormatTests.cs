using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Export.UnityProjects.XrSettings;

namespace AssetRipper.Export.Tests.XrSettings;

/// <summary>
/// Tests for the versions in which the format of the VR settings is known.
/// </summary>
internal class PerBuildTargetFormatTests
{
	[Test]
	[Arguments("3.2.17", false)]
	[Arguments("4.0.1", true)]
	[Arguments("4.4.0", true)]
	[Arguments("4.5.3", true)]
	[Arguments("4.7.0", true)]
	[Arguments("4.8.0", false)]
	[Arguments("7.0.0", false)]
	public async Task OnlyCheckedVersionsAreKnown(string version, bool known)
	{
		await Assert.That(PerBuildTargetFormat.General.IsKnownVersion(version)).IsEqualTo(known);
	}

	[Test]
	public async Task EveryIndexedVersionWithTheSettingsIsKnown()
	{
		// A new version in the index has to be read before its settings are written.
		string[] unknown = PackageScriptIndex.GetEmbedded().Packages
			.Where(p => PerBuildTargetFormat.All.Any(f => p.Name == f.PackageName && p.DefinesAssembly(f.AssemblyName) && !f.IsKnownVersion(p.Version)))
			.Select(p => $"{p.Name}@{p.Version}")
			.ToArray();

		await Assert.That(unknown).IsEmpty();
	}
}
