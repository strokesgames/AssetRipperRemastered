using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Primitives;
using ScriptIdentity = AssetRipper.Export.UnityProjects.ScriptRecovery.Packages.PackageRestorationPlanner.ScriptIdentity;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Checks what the embedded package script index covers, so that a regenerated index does not lose packages that real games need.
/// </summary>
internal class PackageIndexCoverageTests
{
	private const string LightTransport = "com.unity.rendering.light-transport";
	private const string LightTransportRuntime = "Unity.Rendering.LightTransport.Runtime";

	/// <summary>
	/// A Unity 6 patch release without an editor in the index, like the one Content Warning was built with.
	/// </summary>
	private static readonly UnityVersion Unity6 = UnityVersion.Parse("6000.0.67f1");

	[Test]
	public async Task EmbeddedIndexDescribesLightTransport()
	{
		PackageScriptIndexFile file = PackageScriptIndexCompression.ReadEmbedded()!;
		PackageScriptSet? set = file.Packages.FirstOrDefault(p => p.Name == LightTransport && p.Version == "1.0.1");

		await Assert.That(set).IsNotNull().Because("URP's core package depends on light-transport from Unity 2023.3 to 6000.2");
		using (Assert.Multiple())
		{
			await Assert.That(set!.Assemblies).Contains(LightTransportRuntime);
			await Assert.That(set.Editors ?? []).Contains("6000.0.79f1");
			await Assert.That(PackageScriptIndex.FindPackageDefining(LightTransportRuntime)).IsEqualTo(LightTransport);
		}
	}

	[Test]
	public async Task EmbeddedIndexDescribesTheDependenciesOfItsPackages()
	{
		PackageScriptIndexFile file = PackageScriptIndexCompression.ReadEmbedded()!;
		HashSet<string> indexed = new(file.Packages.Select(p => p.Name), StringComparer.Ordinal);

		List<string> missing = file.Packages
			.SelectMany(p => (p.Dependencies?.Keys ?? Enumerable.Empty<string>()).Select(d => $"{d} (needed by {p.Name} {p.Version})"))
			.Where(d => !indexed.Contains(d[..d.IndexOf(' ', StringComparison.Ordinal)]))
			.Distinct(StringComparer.Ordinal)
			.ToList();

		await Assert.That(missing).IsEmpty().Because("the planner keeps a package from being restored when it cannot tell what a dependency defines");
	}

	[Test]
	public async Task UniversalRenderPipelineIsRestoredWithItsLightTransportDependency()
	{
		// The Unity 6 URP assemblies of a game such as Content Warning, mapped to packages the way the export does it.
		string[] gameAssemblies =
		[
			"Unity.Burst",
			"Unity.Collections",
			"Unity.Mathematics",
			LightTransportRuntime,
			"Unity.RenderPipelines.Core.Runtime",
			"Unity.RenderPipelines.Universal.Runtime",
		];
		Dictionary<string, string> packageAssemblies = new(StringComparer.Ordinal);
		foreach (string assembly in gameAssemblies)
		{
			packageAssemblies[assembly] = KnownPackageCatalog.GetPackageName(assembly, Unity6) ?? PackageScriptIndex.FindPackageDefining(assembly)!;
		}
		ScriptIdentity volume = new("Unity.RenderPipelines.Core.Runtime", "UnityEngine.Rendering", "Volume");
		ScriptIdentity cameraData = new("Unity.RenderPipelines.Universal.Runtime", "UnityEngine.Rendering.Universal", "UniversalAdditionalCameraData");
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> scripts = new(StringComparer.Ordinal)
		{
			[volume.Assembly] = [volume],
			[cameraData.Assembly] = [cameraData],
		};
		PackageScriptIndex index = PackageScriptIndex.Create(packageAssemblies.Values.Distinct(StringComparer.Ordinal), false, Unity6);
		Dictionary<string, EditorRecommendation> recommendations = new(StringComparer.Ordinal);
		foreach (string package in packageAssemblies.Values.Distinct(StringComparer.Ordinal))
		{
			if (EditorPackageManifests.Find(package, Unity6, false) is { } recommendation)
			{
				recommendations[package] = recommendation;
			}
		}

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(packageAssemblies, scripts, Unity6, index, editorRecommendations: recommendations);

		PackageDecision lightTransport = plan.Decisions.Single(d => d.PackageName == LightTransport);
		using (Assert.Multiple())
		{
			await Assert.That(packageAssemblies[LightTransportRuntime]).IsEqualTo(LightTransport);
			await Assert.That(plan.IsRestored("Unity.RenderPipelines.Core.Runtime")).IsTrue().Because(plan.Decisions.Single(d => d.PackageName == "com.unity.render-pipelines.core").Reason);
			await Assert.That(plan.IsRestored("Unity.RenderPipelines.Universal.Runtime")).IsTrue();
			await Assert.That(lightTransport.Restored).IsTrue().Because("the Package Manager installs it for the core package, so the game's copy is not exported");
			await Assert.That(lightTransport.InManifest).IsFalse();
			await Assert.That(lightTransport.Version).IsEqualTo("1.0.1");
			await Assert.That(plan.Dependencies.Select(d => d.Key)).Contains("com.unity.render-pipelines.universal");
			await Assert.That(plan.Dependencies.Select(d => d.Key)).DoesNotContain(LightTransport);
		}
	}

	[Test]
	public async Task AssembliesThatPackagesOnlyShipForTheEditorAreNotAttributedToThem()
	{
		// Content Warning ships Mono.Cecil for its mods. com.unity.nuget.mono-cecil, which com.unity.collections depends on,
		// ships an editor-only Mono.Cecil, so the game's copy does not come from it.
		using (Assert.Multiple())
		{
			await Assert.That(PackageScriptIndex.FindPackageDefining("Mono.Cecil")).IsNull();
			await Assert.That(ScriptAssemblyClassifier.Classify("Mono.Cecil", null, new Dictionary<string, UnityGuid>(), Unity6)).IsEqualTo(ScriptOwnership.Framework);
		}
	}

	[Test]
	[Arguments("System.IO.Hashing")]
	[Arguments("System.Runtime.CompilerServices.Unsafe")]
	public async Task LibrariesNextToATestAssemblyThatPlayersContainAreAttributedToTheirPackage(string assembly)
	{
		// com.unity.collections keeps both next to its test assembly, enabled for every platform, and Unity 6 players with URP
		// contain the package's copies. When collections is restored, the package supplies them, so the game's copies are not exported.
		await Assert.That(PackageScriptIndex.FindPackageDefining(assembly)).IsEqualTo("com.unity.collections");
	}

	[Test]
	public async Task ThirdPartyLibrariesThatProjectsCanReplaceAreNotAttributedToThePackageThatBundlesThem()
	{
		// com.unity.services.wire bundles websocket-sharp, and projects that bring their own build leave it out with
		// WIRE_EXCLUDE_WEBSOCKETSHARP. Content Warning ships Photon's websocket-sharp and no Unity Services assembly.
		string[] gameAssemblies = ["Newtonsoft.Json", "Photon3Unity3D", "PhotonRealtime", "websocket-sharp"];
		Dictionary<string, string> packageAssemblies = new(StringComparer.Ordinal);
		foreach (string assembly in gameAssemblies)
		{
			if (ScriptAssemblyClassifier.Classify(assembly, null, new Dictionary<string, UnityGuid>(), Unity6) == ScriptOwnership.UnityPackage
				&& (KnownPackageCatalog.GetPackageName(assembly, Unity6) ?? PackageScriptIndex.FindPackageDefining(assembly)) is { } package)
			{
				packageAssemblies[assembly] = package;
			}
		}
		PackageScriptIndex index = PackageScriptIndex.Create(packageAssemblies.Values.Distinct(StringComparer.Ordinal), false, Unity6);

		// Decompiled mode restores packages whose scripts no component uses.
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(packageAssemblies, new Dictionary<string, IReadOnlyCollection<ScriptIdentity>>(), Unity6, index, restoreUnusedPackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(PackageScriptIndex.FindPackageDefining("websocket-sharp")).IsNull();
			await Assert.That(packageAssemblies.Keys).IsEquivalentTo(new[] { "Newtonsoft.Json" });
			await Assert.That(plan.IsRestored("Newtonsoft.Json")).IsTrue().Because("the test must exercise a plan that restores unused packages");
			await Assert.That(plan.IsRestored("websocket-sharp")).IsFalse();
			await Assert.That(plan.Decisions.Select(d => d.PackageName)).DoesNotContain("com.unity.services.wire");
			await Assert.That(plan.Dependencies.Select(d => d.Key)).DoesNotContain("com.unity.services.wire");
		}
	}

	[Test]
	public async Task EditorManifestsRecommendPackagesOutsideTheCatalog()
	{
		// Light-transport is not in the catalog: it is only indexed as a dependency. Local editor manifests must not hide
		// what the embedded manifests say about it.
		EditorRecommendation? recommendation = EditorPackageManifests.Find(LightTransport, Unity6, true);

		await Assert.That(recommendation?.Version).IsEqualTo("1.0.1");
	}
}
