using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Primitives;
using ScriptIdentity = AssetRipper.Export.UnityProjects.ScriptRecovery.Packages.PackageRestorationPlanner.ScriptIdentity;

namespace AssetRipper.Tests.ScriptRecovery;

internal class PackageResolutionTests
{
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");

	private const string GuidA = "0123456789abcdef0123456789abcdef";
	private const string GuidB = "fedcba9876543210fedcba9876543210";
	private const string GuidC = "00000000000000000000000000000abc";
	private const string GuidD = "11111111111111111111111111111111";

	private static PackageScriptSet Set(string name, string version, params string[][] scripts)
	{
		return new PackageScriptSet
		{
			Name = name,
			Version = version,
			Source = PackageScriptSet.EmbeddedSource,
			Assemblies = scripts.Select(s => s[0]).Distinct().Order(StringComparer.Ordinal).ToList(),
			Scripts = scripts.ToList(),
		};
	}

	private static PackageScriptIndex Index(params PackageScriptSet[] sets)
	{
		PackageScriptIndex index = new();
		foreach (PackageScriptSet set in sets)
		{
			index.Add(set);
		}
		return index;
	}

	private static Dictionary<string, IReadOnlyCollection<ScriptIdentity>> Scripts(params ScriptIdentity[] scripts)
	{
		return scripts.GroupBy(s => s.Assembly).ToDictionary(g => g.Key, g => (IReadOnlyCollection<ScriptIdentity>)g.ToList());
	}

	private static PackageDecision Single(PackageRestorationPlan plan)
	{
		Assert.That(plan.Decisions, Has.Count.EqualTo(1));
		return plan.Decisions[0];
	}

	[Test]
	public void DeclaredVersionIsExact()
	{
		string[] script = ["Unity.InputSystem", "UnityEngine.InputSystem.UI", "InputSystemUIInputModule", GuidA];
		PackageScriptIndex index = Index(Set("com.unity.inputsystem", "1.6.3", script), Set("com.unity.inputsystem", "1.7.0", script), Set("com.unity.inputsystem", "1.8.0", script));
		ScriptIdentity used = new("Unity.InputSystem", "UnityEngine.InputSystem.UI", "InputSystemUIInputModule");

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.InputSystem"] = "com.unity.inputsystem" },
			Scripts(used),
			UnityVersion.Parse("2022.3.62f3"),
			index,
			new Dictionary<string, IReadOnlyCollection<string>> { ["com.unity.inputsystem"] = ["1.6.3"] });

		PackageDecision decision = Single(plan);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.True);
			Assert.That(decision.Version, Is.EqualTo("1.6.3"));
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Exact));
			Assert.That(plan.Dependencies, Is.EquivalentTo(new[] { new KeyValuePair<string, string>("com.unity.inputsystem", "1.6.3") }));
			Assert.That(plan.TryGetScriptByGuid(UnityGuid.Parse(GuidA), out var restored), Is.True);
			Assert.That(restored.Class, Is.EqualTo("InputSystemUIInputModule"));
		}
	}

	[Test]
	public void EditorBundleOfTheExactUnityVersionIsExact()
	{
		PackageScriptSet older = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		older.Editors = ["2021.3.45f2"];
		PackageScriptSet newer = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA], ["UnityEngine.UI", "UnityEngine.UI", "Toggle", GuidB]);
		newer.Editors = ["2021.3.58f1"];
		ScriptIdentity used = new("UnityEngine.UI", "UnityEngine.UI", "Image");

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["UnityEngine.UI"] = "com.unity.ugui" }, Scripts(used), Unity2021, Index(older, newer)));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.True);
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Exact));
			Assert.That(decision.Reason, Does.Contain("2021.3.58f1"));
		}
	}

	[Test]
	public void EditorBundleOfAnotherPatchIsInferred()
	{
		PackageScriptSet bundle = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		bundle.Editors = ["2021.3.45f2"];
		ScriptIdentity used = new("UnityEngine.UI", "UnityEngine.UI", "Image");

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["UnityEngine.UI"] = "com.unity.ugui" }, Scripts(used), Unity2021, Index(bundle)));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.True);
			Assert.That(decision.Version, Is.EqualTo("1.0.0"));
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Inferred));
			Assert.That(decision.Reason, Does.Contain("2021.3.45f2"));
		}
	}

	[Test]
	public void ScriptFingerprintSelectsTheOnlyMatchingVersion()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		string[] camera = ["Cinemachine", "Cinemachine", "CinemachineVirtualCamera", GuidB];
		string[] added = ["Cinemachine", "Cinemachine", "CinemachineSplineRoll", GuidC];
		PackageScriptIndex index = Index(Set("com.unity.cinemachine", "2.8.9", brain, camera), Set("com.unity.cinemachine", "2.10.3", brain, camera, added));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		// Builds contain a MonoScript for every script file, including unused ones.
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> all = Scripts(used, new("Cinemachine", "Cinemachine", "CinemachineVirtualCamera"), new("Cinemachine", "Cinemachine", "CinemachineSplineRoll"));

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), Unity2021, index, null, all));

		using (Assert.EnterMultipleScope())
		{
			// 2.8.9 is the default for 2021.3, but it lacks a script the game has.
			Assert.That(decision.Version, Is.EqualTo("2.10.3"));
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Matched));
			Assert.That(decision.Candidates.Single(c => c.Version == "2.8.9").Missing, Is.EqualTo(1));
			Assert.That(decision.Candidates.Single(c => c.Version == "2.10.3").Missing, Is.Zero);
		}
	}

	[Test]
	public void DefaultVersionIsUsedWhenSeveralVersionsMatch()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", "f4688fdb7df04437aeb418b961361dc5"];
		PackageScriptIndex index = Index(Set("com.unity.textmeshpro", "3.0.6", text), Set("com.unity.textmeshpro", "3.0.7", text), Set("com.unity.textmeshpro", "3.0.9", text));
		ScriptIdentity used = new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI");

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.TextMeshPro"] = "com.unity.textmeshpro" }, Scripts(used), Unity2021, index));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Version, Is.EqualTo("3.0.6"));
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Inferred));
			Assert.That(decision.MappedScriptCount, Is.EqualTo(1));
		}
	}

	[Test]
	public void EditorMinimumExcludesOlderVersionsAndRecommendationIsTheDefault()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		PackageScriptIndex index = Index(
			Set("com.unity.cinemachine", "2.8.9", brain),
			Set("com.unity.cinemachine", "2.10.3", brain),
			Set("com.unity.cinemachine", "2.10.5", brain));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		Dictionary<string, EditorRecommendation> editor = new() { ["com.unity.cinemachine"] = new("2021.3.58f1", true, "2.10.3", "2.10.3") };

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), Unity2021, index, null, null, editor));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Version, Is.EqualTo("2.10.3"));
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.Inferred));
			Assert.That(decision.Reason, Does.Contain("Unity 2021.3.58f1 recommends"));
			Assert.That(decision.Reason, Does.Contain("accepts version 2.10.3 or newer"));
		}
	}

	[Test]
	public void MinimumOfAnotherEditorReleaseIsOnlyAPreference()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		PackageScriptIndex index = Index(Set("com.unity.cinemachine", "2.8.9", brain), Set("com.unity.cinemachine", "2.10.3", brain));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		// The closest editor release is newer than the game's, so its minimum may not have applied to the game.
		Dictionary<string, EditorRecommendation> editor = new() { ["com.unity.cinemachine"] = new("2021.3.58f1", false, "2.8.9", "2.10.3") };

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), UnityVersion.Parse("2021.3.20f1"), index, null, null, editor));

		Assert.That(decision.Version, Is.EqualTo("2.8.9"));
	}

	[Test]
	public void RestoredPackageIsNotOlderThanAnotherRestoredPackageRequires()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		string[] image = ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidB];
		PackageScriptSet tmp = Set("com.unity.textmeshpro", "3.0.6", text);
		tmp.Dependencies = new() { ["com.unity.ugui"] = "1.2.0" };
		PackageScriptIndex index = Index(tmp, Set("com.unity.ugui", "1.0.0", image), Set("com.unity.ugui", "1.2.0", image));
		Dictionary<string, string> assemblies = new() { ["Unity.TextMeshPro"] = "com.unity.textmeshpro", ["UnityEngine.UI"] = "com.unity.ugui" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI"), new("UnityEngine.UI", "UnityEngine.UI", "Image")), Unity2021, index);

		PackageDecision ugui = plan.Decisions.Single(d => d.PackageName == "com.unity.ugui");
		using (Assert.EnterMultipleScope())
		{
			// 1.0.0 is the default for 2021.3, but the restored TextMeshPro needs 1.2.0.
			Assert.That(ugui.Version, Is.EqualTo("1.2.0"));
			Assert.That(ugui.Reason, Does.Contain("com.unity.textmeshpro 3.0.6 requires com.unity.ugui 1.2.0 or newer"));
			Assert.That(plan.Dependencies, Does.Contain(new KeyValuePair<string, string>("com.unity.ugui", "1.2.0")));
		}
	}

	[Test]
	public void PackageIsLeftToThePackageManagerWhenNoRequiredVersionIsKnown()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		PackageScriptSet tmp = Set("com.unity.textmeshpro", "3.0.6", text);
		tmp.Dependencies = new() { ["com.unity.ugui"] = "1.5.0" };
		PackageScriptIndex index = Index(tmp, Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidB]));
		Dictionary<string, string> assemblies = new() { ["Unity.TextMeshPro"] = "com.unity.textmeshpro", ["UnityEngine.UI"] = "com.unity.ugui" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI"), new("UnityEngine.UI", "UnityEngine.UI", "Image")), Unity2021, index);

		PackageDecision ugui = plan.Decisions.Single(d => d.PackageName == "com.unity.ugui");
		using (Assert.EnterMultipleScope())
		{
			Assert.That(ugui.Restored, Is.True);
			Assert.That(ugui.InManifest, Is.False);
			Assert.That(plan.Dependencies.Select(p => p.Key), Is.EqualTo(new[] { "com.unity.textmeshpro" }));
			Assert.That(plan.TryGetScriptByGuid(UnityGuid.Parse(GuidB), out _), Is.True);
		}
	}

	[Test]
	public void PackageIsNotRestoredWhenItsDependencyKeepsExportedAssemblies()
	{
		// TextMeshPro needs uGUI, but uGUI has a script no known version contains, so its assemblies are exported:
		// restoring TextMeshPro would make the Package Manager install a second UnityEngine.UI.
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		PackageScriptSet tmp = Set("com.unity.textmeshpro", "3.0.6", text);
		tmp.Dependencies = new() { ["com.unity.ugui"] = "1.0.0" };
		PackageScriptIndex index = Index(tmp, Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidB]));
		Dictionary<string, string> assemblies = new() { ["Unity.TextMeshPro"] = "com.unity.textmeshpro", ["UnityEngine.UI"] = "com.unity.ugui" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI"), new("UnityEngine.UI", "UnityEngine.UI", "ModifiedImage")), Unity2021, index);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(plan.IsRestored("UnityEngine.UI"), Is.False);
			Assert.That(plan.IsRestored("Unity.TextMeshPro"), Is.False);
			Assert.That(plan.Decisions.Single(d => d.PackageName == "com.unity.textmeshpro").Reason, Does.Contain("depends on com.unity.ugui"));
			Assert.That(plan.Dependencies, Is.Empty);
			Assert.That(plan.RestoredScriptCount, Is.Zero);
		}
	}

	[Test]
	public void UnusedDependencyIsRestoredWithThePackageThatNeedsIt()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		PackageScriptSet tmp = Set("com.unity.textmeshpro", "3.0.6", text);
		tmp.Dependencies = new() { ["com.unity.ugui"] = "1.0.0" };
		PackageScriptIndex index = Index(tmp, Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidB]));
		Dictionary<string, string> assemblies = new() { ["Unity.TextMeshPro"] = "com.unity.textmeshpro", ["UnityEngine.UI"] = "com.unity.ugui" };

		// No component uses a uGUI script.
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new ScriptIdentity("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI")), Unity2021, index);

		PackageDecision ugui = plan.Decisions.Single(d => d.PackageName == "com.unity.ugui");
		using (Assert.EnterMultipleScope())
		{
			Assert.That(plan.IsRestored("Unity.TextMeshPro"), Is.True);
			Assert.That(ugui.Restored, Is.True);
			Assert.That(ugui.InManifest, Is.False, "the Package Manager installs it as a dependency");
			Assert.That(ugui.Reason, Does.Contain("com.unity.textmeshpro depends on this package"));
		}
	}

	[Test]
	public void DependencyTheGameOnlyNamesDoesNotKeepThePackageFromBeingRestored()
	{
		// Cinemachine 2 depends on the Test Framework. Builds leave UnityEngine.TestRunner out but keep MonoScripts that name it,
		// so nothing of the Test Framework is exported, and the copy the Package Manager installs conflicts with nothing.
		PackageScriptSet cinemachine = Set("com.unity.cinemachine", "2.10.3", ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA]);
		cinemachine.Dependencies = new() { ["com.unity.test-framework"] = "1.1.31" };
		// The known version does not define UnityEngine.TestRunner.
		PackageScriptIndex index = Index(cinemachine, Set("com.unity.test-framework", "1.1.33", ["UnityEditor.TestRunner", "UnityEditor.TestTools", "TestRunnerWindow", GuidB]));
		Dictionary<string, string> assemblies = new() { ["Cinemachine"] = "com.unity.cinemachine", ["UnityEngine.TestRunner"] = "com.unity.test-framework" };
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> used = Scripts(new ScriptIdentity("Cinemachine", "Cinemachine", "CinemachineBrain"));
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> all = Scripts(
			new ScriptIdentity("Cinemachine", "Cinemachine", "CinemachineBrain"),
			new ScriptIdentity("UnityEngine.TestRunner", "UnityEngine.TestTools.TestRunner", "PlaymodeTestsController"));

		PackageRestorationPlan withAssembly = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index, allScripts: all);
		PackageRestorationPlan namesOnly = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index, allScripts: all, absentAssemblies: ["UnityEngine.TestRunner"]);

		PackageDecision testFramework = namesOnly.Decisions.Single(d => d.PackageName == "com.unity.test-framework");
		using (Assert.EnterMultipleScope())
		{
			Assert.That(withAssembly.IsRestored("Cinemachine"), Is.False, "the game's UnityEngine.TestRunner would be exported next to the package's");
			Assert.That(namesOnly.IsRestored("Cinemachine"), Is.True);
			Assert.That(namesOnly.Dependencies.Select(p => p.Key), Is.EqualTo(new[] { "com.unity.cinemachine" }));
			Assert.That(testFramework.Restored, Is.True);
			Assert.That(testFramework.InManifest, Is.False, "the Package Manager installs it as a dependency");
			Assert.That(testFramework.Reason, Does.Contain("The game contains none of its assemblies"));
		}
	}

	[Test]
	public void DependencyRestoredForAPackageThatIsNotRestoredIsReleased()
	{
		// A needs B and C. B is restored for A, then C turns out not to be restorable, so A is not restored either.
		// B must then be exported again, because nothing would install it.
		PackageScriptSet a = Set("com.example.a", "1.0.0", ["Example.A", "A", "AScript", GuidA]);
		a.Dependencies = new() { ["com.example.b"] = "1.0.0", ["com.example.c"] = "1.0.0" };
		PackageScriptIndex index = Index(a, Set("com.example.b", "1.0.0", ["Example.B", "B", "BScript", GuidB]), Set("com.example.c", "1.0.0", ["Example.C", "C", "CScript", GuidC]));
		Dictionary<string, string> assemblies = new() { ["Example.A"] = "com.example.a", ["Example.B"] = "com.example.b", ["Example.C"] = "com.example.c" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Example.A", "A", "AScript"), new("Example.C", "C", "Unknown")), Unity2021, index);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(plan.IsRestored("Example.A"), Is.False);
			Assert.That(plan.IsRestored("Example.B"), Is.False, "nothing would install it");
			Assert.That(plan.IsRestored("Example.C"), Is.False);
			Assert.That(plan.Dependencies, Is.Empty);
		}
	}

	[Test]
	public void PackageWhoseUnknownDependencyProbablyDefinesAGameAssemblyIsNotRestored()
	{
		// The index does not describe light-transport, but the game's Unity.Rendering.LightTransport.Runtime is exported as before:
		// restoring the core package would make the Package Manager install a second copy of it.
		PackageScriptSet core = Set("com.unity.render-pipelines.core", "17.0.4", ["Unity.RenderPipelines.Core.Runtime", "UnityEngine.Rendering", "Volume", GuidA]);
		core.Dependencies = new() { ["com.unity.rendering.light-transport"] = "1.0.1", ["com.unity.modules.physics"] = "1.0.0" };
		PackageScriptIndex index = Index(core);
		Dictionary<string, string> assemblies = new() { ["Unity.RenderPipelines.Core.Runtime"] = "com.unity.render-pipelines.core" };
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> used = Scripts(new ScriptIdentity("Unity.RenderPipelines.Core.Runtime", "UnityEngine.Rendering", "Volume"));

		PackageRestorationPlan withAssembly = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index,
			unattributedAssemblies: ["Unity.Multiplayer.Center.Common", "Unity.Rendering.LightTransport.Runtime"]);
		PackageRestorationPlan without = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index,
			unattributedAssemblies: ["Unity.Multiplayer.Center.Common", "UnityEngine.PhysicsModule"]);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(withAssembly.IsRestored("Unity.RenderPipelines.Core.Runtime"), Is.False);
			Assert.That(Single(withAssembly).Reason, Does.Contain("Unity.Rendering.LightTransport.Runtime"));
			Assert.That(without.IsRestored("Unity.RenderPipelines.Core.Runtime"), Is.True, "unrelated assemblies and engine modules do not matter");
		}
	}

	[Test]
	public void PackageTheGameOnlyNamesIsNotRestoredOnItsOwn()
	{
		PackageScriptIndex index = Index(Set("com.unity.test-framework", "1.1.33", ["UnityEditor.TestRunner", "UnityEditor.TestTools", "TestRunnerWindow", GuidB]));
		Dictionary<string, string> assemblies = new() { ["UnityEngine.TestRunner"] = "com.unity.test-framework" };

		// Decompiled mode restores unused packages, but this one would replace nothing.
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index, restoreUnusedPackages: true, absentAssemblies: ["UnityEngine.TestRunner"]);

		PackageDecision decision = Single(plan);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.False);
			Assert.That(decision.Reason, Does.Contain("contains none of the package's assemblies"));
			Assert.That(plan.Dependencies, Is.Empty);
		}
	}

	[Test]
	public void UnusedPackageKeepsTheGameAssembliesUnlessRequested()
	{
		PackageScriptIndex index = Index(Set("com.unity.mathematics", "1.2.6", ["Unity.Mathematics", "Unity.Mathematics", "math", GuidA]));
		Dictionary<string, string> assemblies = new() { ["Unity.Mathematics"] = "com.unity.mathematics" };

		PackageRestorationPlan exported = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index);
		PackageRestorationPlan restored = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index, restoreUnusedPackages: true);

		using (Assert.EnterMultipleScope())
		{
			Assert.That(exported.IsRestored("Unity.Mathematics"), Is.False);
			Assert.That(exported.Dependencies, Is.Empty);
			Assert.That(restored.IsRestored("Unity.Mathematics"), Is.True);
			Assert.That(restored.Dependencies, Is.EqualTo(new[] { new KeyValuePair<string, string>("com.unity.mathematics", "1.2.6") }));
		}
	}

	[Test]
	public void PackageIsNotRestoredWhenAnAssemblyIsNotPartOfIt()
	{
		string[] script = ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA];
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", script));
		Dictionary<string, string> assemblies = new() { ["Unity.Timeline"] = "com.unity.timeline", ["Unity.Timeline.Custom"] = "com.unity.timeline" };

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			assemblies, Scripts(new ScriptIdentity("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset")), Unity2021, index));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.False);
			Assert.That(decision.Reason, Does.Contain("Unity.Timeline.Custom"));
		}
	}

	[Test]
	public void PrecompiledAssembliesOfAPackageCount()
	{
		PackageScriptSet set = Set("com.unity.nuget.newtonsoft-json", "3.2.1");
		set.PrecompiledAssemblies = ["Newtonsoft.Json"];
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Newtonsoft.Json"] = "com.unity.nuget.newtonsoft-json" }, Scripts(), Unity2021, Index(set), restoreUnusedPackages: true);
		Assert.That(plan.IsRestored("Newtonsoft.Json"), Is.True);
	}

	[TestCase("UnityEngine.UnityConsentModule", ScriptOwnership.UnityBuiltIn)]
	[TestCase("__Generated", ScriptOwnership.UnityBuiltIn)]
	[TestCase("Unity.XR.Interaction.Toolkit.Samples.StarterAssets", ScriptOwnership.GameSource)]
	[TestCase("UnityEngine.XR.LegacyInputHelpers", ScriptOwnership.UnityPackage)]
	public void SpecialAssembliesAreClassified(string name, ScriptOwnership expected)
	{
		Assert.That(ScriptAssemblyClassifier.Classify(name, null, new Dictionary<string, UnityGuid>(), Unity2021), Is.EqualTo(expected));
	}

	[TestCase("[]")]
	[TestCase("null")]
	[TestCase("{ \"name\": 5 }")]
	[TestCase("not json")]
	public void MalformedPackageJsonIsIgnored(string packageJson)
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", "BrokenPackage_" + Guid.NewGuid().ToString("N"));
		try
		{
			Write(root, "package.json", packageJson);
			Assert.That(PackageFolderScanner.Scan(root), Is.Null);
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public void PackageArchiveIsScannedLikeAFolder()
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", "PackageArchive_" + Guid.NewGuid().ToString("N"));
		try
		{
			Directory.CreateDirectory(root);
			string archive = Path.Combine(root, "com.example.widgets-1.2.3.tgz");
			using (FileStream stream = File.Create(archive))
			using (System.IO.Compression.GZipStream compressed = new(stream, System.IO.Compression.CompressionLevel.Fastest))
			using (System.Formats.Tar.TarWriter writer = new(compressed))
			{
				AddEntry(writer, "package/package.json", """{ "name": "com.example.widgets", "version": "1.2.3", "dependencies": { "com.unity.ugui": "1.0.0", "com.unity.modules.ui": "1.0.0" } }""");
				AddEntry(writer, "package/Runtime/Example.Widgets.asmdef", """{ "name": "Example.Widgets" }""");
				AddEntry(writer, "package/Runtime/Spinner.cs", "namespace Example.Widgets { public class Spinner { } }");
				AddEntry(writer, "package/Runtime/Spinner.cs.meta", $"fileFormatVersion: 2\nguid: {GuidA}\n");
				AddEntry(writer, "package/Samples~/Sample.cs", "public class Sample { }");
				AddEntry(writer, "package/Samples~/Sample.cs.meta", $"fileFormatVersion: 2\nguid: {GuidB}\n");
			}

			PackageScriptSet? set = PackageFolderScanner.Scan(archive);

			Assert.That(set, Is.Not.Null);
			using (Assert.EnterMultipleScope())
			{
				Assert.That(set!.Version, Is.EqualTo("1.2.3"));
				Assert.That(set.Scripts, Is.EqualTo(new[] { new[] { "Example.Widgets", "Example.Widgets", "Spinner", GuidA } }));
				Assert.That(set.Dependencies, Is.EqualTo(new Dictionary<string, string> { ["com.unity.ugui"] = "1.0.0" }));
				Assert.That(PackageLocations.TryGetArchiveVersion(archive, "com.example.widgets", out string? version), Is.True);
				Assert.That(version, Is.EqualTo("1.2.3"));
				Assert.That(PackageLocations.TryGetArchiveVersion(archive, "com.example", out _), Is.False);
			}
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}

	private static void AddEntry(System.Formats.Tar.TarWriter writer, string name, string content)
	{
		System.Formats.Tar.PaxTarEntry entry = new(System.Formats.Tar.TarEntryType.RegularFile, name)
		{
			DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)),
		};
		writer.WriteEntry(entry);
	}

	[Test]
	public void PackageWithAnUnknownScriptIsNotRestored()
	{
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA]));
		ScriptIdentity known = new("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset");
		ScriptIdentity unknown = new("Unity.Timeline", "UnityEngine.Timeline", "ModifiedTrack");

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Timeline"] = "com.unity.timeline" }, Scripts(known, unknown), Unity2021, index);

		PackageDecision decision = Single(plan);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.False);
			Assert.That(decision.UnresolvedScripts, Is.EqualTo(new[] { "UnityEngine.Timeline.ModifiedTrack (Unity.Timeline)" }));
			Assert.That(plan.IsRestored("Unity.Timeline"), Is.False);
			Assert.That(plan.RestoredScriptCount, Is.Zero);
			Assert.That(plan.Dependencies, Is.Empty);
		}
	}

	[Test]
	public void PackageWithoutKnownVersionsIsNotRestored()
	{
		ScriptIdentity used = new("Unity.Splines", "UnityEngine.Splines", "SplineContainer");
		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Splines"] = "com.unity.splines" }, Scripts(used), Unity2021, Index()));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Restored, Is.False);
			Assert.That(decision.Version, Is.Null);
			Assert.That(decision.VersionEvidence, Is.EqualTo(PackageVersionEvidence.None));
			Assert.That(decision.UnresolvedScripts, Has.Count.EqualTo(1));
		}
	}

	[Test]
	public void VersionsForNewerEditorsAreNotConsidered()
	{
		string[] script = ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA];
		PackageScriptSet newer = Set("com.unity.timeline", "1.8.7", script);
		newer.Unity = "2023.1";
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", script), newer);
		ScriptIdentity used = new("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset");

		PackageDecision decision = Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Timeline"] = "com.unity.timeline" }, Scripts(used), Unity2021, index));

		using (Assert.EnterMultipleScope())
		{
			Assert.That(decision.Version, Is.EqualTo("1.6.5"));
			Assert.That(decision.Candidates.Select(c => c.Version), Is.EqualTo(new[] { "1.6.5" }));
		}
	}

	[Test]
	public void PlansAreDeterministic()
	{
		string[] a = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		string[] b = ["Unity.TextMeshPro", "TMPro", "TMP_Dropdown", GuidB];
		ScriptIdentity[] used = [new("Unity.TextMeshPro", "TMPro", "TMP_Dropdown"), new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI")];
		string Describe(PackageScriptSet[] sets, ScriptIdentity[] scripts)
		{
			PackageRestorationPlan plan = PackageRestorationPlanner.Create(
				new Dictionary<string, string> { ["Unity.TextMeshPro"] = "com.unity.textmeshpro" }, Scripts(scripts), Unity2021, Index(sets));
			PackageDecision d = Single(plan);
			return $"{d.Version}|{d.VersionEvidence}|{d.Reason}|{string.Join(",", d.Candidates)}";
		}

		string first = Describe([Set("com.unity.textmeshpro", "3.0.6", a, b), Set("com.unity.textmeshpro", "3.0.9", a, b)], used);
		string second = Describe([Set("com.unity.textmeshpro", "3.0.9", a, b), Set("com.unity.textmeshpro", "3.0.6", a, b)], used.Reverse().ToArray());
		Assert.That(second, Is.EqualTo(first));
	}

	[Test]
	public void ScriptsWithoutNamespaceMatchByAssemblyAndClass()
	{
		PackageScriptSet set = Set("com.unity.textmeshpro", "3.0.6",
			["Unity.TextMeshPro", "TMPro", "TMP_Vertex", GuidA],
			["Unity.TextMeshPro", "TMPro", "Shared", GuidB],
			["Unity.TextMeshPro", "TMPro.Other", "Shared", GuidC]);

		using (Assert.EnterMultipleScope())
		{
			// Unity leaves the namespace empty for files whose class is a struct, interface or enum.
			Assert.That(set.TryGetGuid("Unity.TextMeshPro", "", "TMP_Vertex", out string? guid, out bool assemblyMatched), Is.True);
			Assert.That(guid, Is.EqualTo(GuidA));
			Assert.That(assemblyMatched, Is.True);
			// Ambiguous in the assembly
			Assert.That(set.TryGetGuid("Unity.TextMeshPro", "", "Shared", out _, out _), Is.False);
			// A renamed assembly is matched by namespace and class only.
			Assert.That(set.TryGetGuid("TextMeshPro", "TMPro", "TMP_Vertex", out _, out assemblyMatched), Is.True);
			Assert.That(assemblyMatched, Is.False);
			Assert.That(set.TryGetGuid("Unity.TextMeshPro", "TMPro", "Missing", out _, out _), Is.False);
		}
	}

	[Test]
	public void IndexKeepsSameVersionContentsAndPutsLocalCopiesFirst()
	{
		PackageScriptSet embeddedA = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		PackageScriptSet embeddedB = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Toggle", GuidB]);
		PackageScriptSet local = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		local.Source = "C:/Packages/com.unity.ugui";
		PackageScriptSet localAgain = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidD]);
		localAgain.Source = "C:/Packages/com.unity.ugui";
		PackageScriptSet older = Set("com.unity.ugui", "0.9.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);

		PackageScriptIndex index = Index(embeddedA, embeddedB, local, older, localAgain);
		IReadOnlyList<PackageScriptSet> versions = index.GetVersions("com.unity.ugui");

		Assert.That(versions, Is.EqualTo(new[] { older, localAgain, embeddedA, embeddedB }));
	}

	[TestCase("1.0.0-preview.12", "1.0.0", -1)]
	[TestCase("2.10.3", "2.8.9", 1)]
	[TestCase("3.0.6", "3.0.6", 0)]
	[TestCase("1.2", "1.2.0", 0)]
	[TestCase("1.0.0-pre.2", "1.0.0-pre.1", 1)]
	[TestCase("1.0.0-preview.9", "1.0.0-preview.12", -1)]
	[TestCase("1.0.0-exp.4", "1.0.0-exp.4.1", -1)]
	public void PackageVersionsCompareNumerically(string a, string b, int expected)
	{
		Assert.That(Math.Sign(PackageScriptIndex.ComparePackageVersions(a, b)), Is.EqualTo(expected));
	}

	[TestCase(@"C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\Resources\PackageManager\BuiltInPackages\com.unity.ugui", "2022.3.62f3")]
	[TestCase(@"D:\Unity\6000.0.79f1\Editor\Data\Resources\PackageManager\BuiltInPackages\com.unity.ugui", "6000.0.79f1")]
	[TestCase("/Applications/Unity/Hub/Editor/2021.3.45f1/Unity.app/Contents/Resources/PackageManager/BuiltInPackages/com.unity.ugui", "2021.3.45f1")]
	[TestCase(@"C:\Users\me\AppData\Local\Unity\cache\packages\packages.unity.com\com.unity.textmeshpro@3.0.6", null)]
	public void EditorVersionIsReadFromBuiltInPackageFolders(string folder, string? expected)
	{
		bool found = PackageLocations.TryGetEditorVersion(folder, out string? version);
		using (Assert.EnterMultipleScope())
		{
			Assert.That(found, Is.EqualTo(expected is not null));
			Assert.That(version, Is.EqualTo(expected));
		}
	}

	[Test]
	public void BundlingEditorIsFoundForTheSameMinorVersion()
	{
		PackageScriptSet set = Set("com.unity.ugui", "1.0.0");
		set.Editors = ["2022.3.10f1", "2022.3.62f3", "2021.3.58f1"];

		using (Assert.EnterMultipleScope())
		{
			Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2022.3.62f3"), out bool exact), Is.EqualTo("2022.3.62f3"));
			Assert.That(exact, Is.True);
			Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2022.3.50f1"), out exact), Is.EqualTo("2022.3.62f3"));
			Assert.That(exact, Is.False);
			Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2023.1.0f1"), out _), Is.Null);
		}
	}

	[Test]
	public void CatalogMapsAssembliesToPackages()
	{
		using (Assert.EnterMultipleScope())
		{
			Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", Unity2021), Is.EqualTo("com.unity.textmeshpro"));
			Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", UnityVersion.Parse("2023.2.0f1")), Is.EqualTo("com.unity.ugui"));
			Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", UnityVersion.Parse("6000.0.79f1")), Is.EqualTo("com.unity.ugui"));
			Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.UI", UnityVersion.Parse("2019.1.0f1")), Is.Null);
			Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.UI", UnityVersion.Parse("2019.2.0f1")), Is.EqualTo("com.unity.ugui"));
			Assert.That(KnownPackageCatalog.GetPackageName("Unity.InputSystem.ForUI", Unity2021), Is.EqualTo("com.unity.inputsystem"));
			Assert.That(KnownPackageCatalog.GetPackageName("Unity.Services.Core.Analytics", Unity2021), Is.EqualTo("com.unity.services.core"));
			Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.Purchasing.Stores", Unity2021), Is.EqualTo("com.unity.purchasing"));
			Assert.That(KnownPackageCatalog.GetPackageName("Purchasing.Common", Unity2021), Is.EqualTo("com.unity.purchasing"));
			Assert.That(KnownPackageCatalog.GetPackageName("Assembly-CSharp", Unity2021), Is.Null);
			Assert.That(KnownPackageCatalog.GetDefaultVersion("com.unity.textmeshpro", Unity2021, "Unity.TextMeshPro"), Is.EqualTo("3.0.6"));
			Assert.That(KnownPackageCatalog.GetDefaultVersion("com.unity.cinemachine", UnityVersion.Parse("6000.0.79f1"), "Unity.Cinemachine"), Is.EqualTo("3.1.2"));
			Assert.That(KnownPackageCatalog.IsEditorBundled("com.unity.ugui", Unity2021), Is.True);
			Assert.That(KnownPackageCatalog.IsEditorBundled("com.unity.textmeshpro", Unity2021), Is.False);
		}
	}

	[Test]
	public void AssembliesAreClassifiedByNameAndMetadata()
	{
		Dictionary<string, UnityGuid> engine = new() { ["UnityEngine.CoreModule"] = UnityGuid.Parse(GuidA) };

		using (Assert.EnterMultipleScope())
		{
			Assert.That(ScriptAssemblyClassifier.Classify("UnityEngine.CoreModule", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.UnityBuiltIn));
			Assert.That(ScriptAssemblyClassifier.Classify("Assembly-CSharp", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.GameSource));
			Assert.That(ScriptAssemblyClassifier.Classify("Assembly-CSharp-firstpass", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.GameSource));
			Assert.That(ScriptAssemblyClassifier.Classify("Unity.TextMeshPro", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.UnityPackage));
			Assert.That(ScriptAssemblyClassifier.Classify("Unity.SomethingNew", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.UnityPackage));
			Assert.That(ScriptAssemblyClassifier.Classify("DOTween", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.KnownThirdParty));
			Assert.That(ScriptAssemblyClassifier.Classify("System.Memory", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.Framework));
			Assert.That(ScriptAssemblyClassifier.Classify("Game.Core", null, engine, Unity2021), Is.EqualTo(ScriptOwnership.GameSource));
			Assert.That(ScriptAssemblyClassifier.Classify("Game.Core", CreateAssembly("Game.Core", new Version(0, 0, 0, 0)), engine, Unity2021), Is.EqualTo(ScriptOwnership.GameSource));
			// A versioned assembly was built outside Unity: a precompiled plugin.
			Assert.That(ScriptAssemblyClassifier.Classify("Vendor.Widgets", CreateAssembly("Vendor.Widgets", new Version(2, 4, 1, 0)), engine, Unity2021), Is.EqualTo(ScriptOwnership.UnknownExternal));
		}
	}

	[Test]
	public void DeclaredVersionsAreReadFromConstantsAndStaticConstructors()
	{
		AssemblyDefinition assembly = CreateAssembly("Unity.InputSystem", new Version(0, 0, 0, 0));
		ModuleDefinition module = assembly.ManifestModule!;
		TypeDefinition type = new("UnityEngine.InputSystem", "InputSystem", TypeAttributes.Public | TypeAttributes.Class, module.CorLibTypeFactory.Object.Type);
		module.TopLevelTypes.Add(type);
		AddConstant(type, "kAssemblyVersion", "1.7.0");
		AddConstant(type, "kDocUrl", "https://docs.unity3d.com/Packages/com.unity.inputsystem@1.7");
		AddConstant(type, "kFallbackVersion", "latest");
		AddConstant(type, "kName", "2.0.0");

		FieldDefinition versionString = new("kVersionString", FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, module.CorLibTypeFactory.String);
		type.Fields.Add(versionString);
		MethodDefinition staticConstructor = type.GetOrCreateStaticConstructor();
		CilInstructionCollection instructions = staticConstructor.CilMethodBody!.Instructions;
		instructions.Clear();
		instructions.Add(CilOpCodes.Ldstr, "1.7.0-pre.1");
		instructions.Add(CilOpCodes.Stsfld, versionString);
		instructions.Add(CilOpCodes.Ret);

		Assert.That(PackageVersionProbe.FindDeclaredVersions(assembly), Is.EqualTo(new[] { "1.7.0", "1.7.0-pre.1" }));
	}

	[Test]
	public void NamespaceOfTheFileClassIsFound()
	{
		using (Assert.EnterMultipleScope())
		{
			Assert.That(PackageFolderScanner.FindNamespace("namespace A.B;\npublic class C { }\n", "C"), Is.EqualTo("A.B"));
			Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    namespace B\n    {\n        public sealed class C : X { }\n    }\n}\n", "C"), Is.EqualTo("A.B"));
			Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class X { }\n}\npublic class C { }\n", "C"), Is.EqualTo(""));
			Assert.That(PackageFolderScanner.FindNamespace("// namespace Fake\nnamespace Real\n{\n    class C { }\n}\n", "C"), Is.EqualTo("Real"));
			Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class X { string s = \"class C\"; }\n}\nnamespace B\n{\n    struct C { }\n}\n", "C"), Is.EqualTo("B"));
			Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class CC { }\n}\n", "C"), Is.EqualTo("A"));
		}
	}

	[Test]
	public void PackageFolderScanReadsRuntimeScriptsOnly()
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", "PackageScan_" + Guid.NewGuid().ToString("N"));
		try
		{
			Write(root, "package.json", """{ "name": "com.example.widgets", "version": "1.2.3", "unity": "2021.3" }""");
			Write(root, "Runtime/Example.Widgets.asmdef", """{ "name": "Example.Widgets" }""");
			WriteScript(root, "Runtime/Spinner.cs", "namespace Example.Widgets\n{\n    public class Spinner : UnityEngine.MonoBehaviour { }\n}\n", GuidA);
			WriteScript(root, "Runtime/Data/Range.cs", "namespace Example.Widgets\n{\n    namespace Data\n    {\n        public struct Range { }\n    }\n}\n", GuidB);
			Write(root, "Runtime/NoMeta.cs", "public class NoMeta { }");
			Write(root, "Editor/Example.Widgets.Editor.asmdef", """{ "name": "Example.Widgets.Editor", "includePlatforms": [ "Editor" ] }""");
			WriteScript(root, "Editor/SpinnerEditor.cs", "public class SpinnerEditor { }", GuidC);
			Write(root, "Tests/Example.Widgets.Tests.asmdef", """{ "name": "Example.Widgets.Tests", "defineConstraints": [ "UNITY_INCLUDE_TESTS" ] }""");
			WriteScript(root, "Tests/SpinnerTests.cs", "public class SpinnerTests { }", GuidD);
			WriteScript(root, "Samples~/Sample.cs", "public class Sample { }", GuidD);

			PackageScriptSet? set = PackageFolderScanner.Scan(root);

			Assert.That(set, Is.Not.Null);
			using (Assert.EnterMultipleScope())
			{
				Assert.That(set!.Name, Is.EqualTo("com.example.widgets"));
				Assert.That(set.Version, Is.EqualTo("1.2.3"));
				Assert.That(set.Unity, Is.EqualTo("2021.3"));
				Assert.That(set.Editors, Is.Null);
				Assert.That(set.Assemblies, Is.EqualTo(new[] { "Example.Widgets" }));
				Assert.That(set.Scripts, Is.EqualTo(new[]
				{
					new[] { "Example.Widgets", "Example.Widgets", "Spinner", GuidA },
					new[] { "Example.Widgets", "Example.Widgets.Data", "Range", GuidB },
				}));
			}
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}

	private static void Write(string root, string relativePath, string content)
	{
		string path = Path.Combine(root, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
	}

	private static void WriteScript(string root, string relativePath, string content, string guid)
	{
		Write(root, relativePath, content);
		Write(root, relativePath + ".meta", $"fileFormatVersion: 2\nguid: {guid}\nMonoImporter:\n  serializedVersion: 2\n");
	}

	private static void AddConstant(TypeDefinition type, string name, string value)
	{
		FieldDefinition field = new(name, FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault, type.DeclaringModule!.CorLibTypeFactory.String);
		field.Constant = Constant.FromValue(value);
		type.Fields.Add(field);
	}

	internal static AssemblyDefinition CreateAssembly(string name, Version version)
	{
		AssemblyDefinition assembly = new(name, version);
		ModuleDefinition module = new(name + ".dll", KnownCorLibs.NetStandard_v2_0_0_0);
		assembly.Modules.Add(module);
		return assembly;
	}
}
