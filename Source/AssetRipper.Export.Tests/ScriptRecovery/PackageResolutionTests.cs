using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Primitives;
using TUnit.Assertions.Enums;
using ScriptIdentity = AssetRipper.Export.UnityProjects.ScriptRecovery.Packages.PackageRestorationPlanner.ScriptIdentity;

namespace AssetRipper.Export.Tests.ScriptRecovery;

internal class PackageResolutionTests
{
	private static readonly UnityVersion Unity2021 = UnityVersion.Parse("2021.3.58f1");

	/// <summary>
	/// Compares script rows element by element; arrays otherwise compare by reference.
	/// </summary>
	private static readonly IEqualityComparer<string[]> RowComparer = EqualityComparer<string[]>.Create(
		(x, y) => x is null ? y is null : y is not null && x.SequenceEqual(y, StringComparer.Ordinal),
		row => row.Length);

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

	private static async Task<PackageDecision> Single(PackageRestorationPlan plan)
	{
		await Assert.That(plan.Decisions).Count().IsEqualTo(1);
		return plan.Decisions[0];
	}

	[Test]
	public async Task DeclaredVersionIsExact()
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

		PackageDecision decision = await Single(plan);
		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsTrue();
			await Assert.That(decision.Version).IsEqualTo("1.6.3");
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Exact);
			await Assert.That(plan.Dependencies).IsEquivalentTo(new[] { new KeyValuePair<string, string>("com.unity.inputsystem", "1.6.3") });
			await Assert.That(plan.TryGetScriptByGuid(UnityGuid.Parse(GuidA), out (string Package, string Assembly, string Namespace, string Class) restored)).IsTrue();
			await Assert.That(restored.Class).IsEqualTo("InputSystemUIInputModule");
		}
	}

	[Test]
	public async Task EditorBundleOfTheExactUnityVersionIsExact()
	{
		PackageScriptSet older = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		older.Editors = ["2021.3.45f2"];
		PackageScriptSet newer = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA], ["UnityEngine.UI", "UnityEngine.UI", "Toggle", GuidB]);
		newer.Editors = ["2021.3.58f1"];
		ScriptIdentity used = new("UnityEngine.UI", "UnityEngine.UI", "Image");

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["UnityEngine.UI"] = "com.unity.ugui" }, Scripts(used), Unity2021, Index(older, newer)));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsTrue();
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Exact);
			await Assert.That(decision.Reason).Contains("2021.3.58f1");
		}
	}

	[Test]
	public async Task EditorBundleOfAnotherPatchIsInferred()
	{
		PackageScriptSet bundle = Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidA]);
		bundle.Editors = ["2021.3.45f2"];
		ScriptIdentity used = new("UnityEngine.UI", "UnityEngine.UI", "Image");

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["UnityEngine.UI"] = "com.unity.ugui" }, Scripts(used), Unity2021, Index(bundle)));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsTrue();
			await Assert.That(decision.Version).IsEqualTo("1.0.0");
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Inferred);
			await Assert.That(decision.Reason).Contains("2021.3.45f2");
		}
	}

	[Test]
	public async Task ScriptFingerprintSelectsTheOnlyMatchingVersion()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		string[] camera = ["Cinemachine", "Cinemachine", "CinemachineVirtualCamera", GuidB];
		string[] added = ["Cinemachine", "Cinemachine", "CinemachineSplineRoll", GuidC];
		PackageScriptIndex index = Index(Set("com.unity.cinemachine", "2.8.9", brain, camera), Set("com.unity.cinemachine", "2.10.3", brain, camera, added));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		// Builds contain a MonoScript for every script file, including unused ones.
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> all = Scripts(used, new("Cinemachine", "Cinemachine", "CinemachineVirtualCamera"), new("Cinemachine", "Cinemachine", "CinemachineSplineRoll"));

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), Unity2021, index, null, all));

		using (Assert.Multiple())
		{
			// 2.8.9 is the default for 2021.3, but it lacks a script the game has.
			await Assert.That(decision.Version).IsEqualTo("2.10.3");
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Matched);
			await Assert.That(decision.Candidates.Single(c => c.Version == "2.8.9").Missing).IsEqualTo(1);
			await Assert.That(decision.Candidates.Single(c => c.Version == "2.10.3").Missing).IsZero();
		}
	}

	[Test]
	public async Task DefaultVersionIsUsedWhenSeveralVersionsMatch()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", "f4688fdb7df04437aeb418b961361dc5"];
		PackageScriptIndex index = Index(Set("com.unity.textmeshpro", "3.0.6", text), Set("com.unity.textmeshpro", "3.0.7", text), Set("com.unity.textmeshpro", "3.0.9", text));
		ScriptIdentity used = new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI");

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.TextMeshPro"] = "com.unity.textmeshpro" }, Scripts(used), Unity2021, index));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Version).IsEqualTo("3.0.6");
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Inferred);
			await Assert.That(decision.MappedScriptCount).IsEqualTo(1);
		}
	}

	[Test]
	public async Task EditorMinimumExcludesOlderVersionsAndRecommendationIsTheDefault()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		PackageScriptIndex index = Index(
			Set("com.unity.cinemachine", "2.8.9", brain),
			Set("com.unity.cinemachine", "2.10.3", brain),
			Set("com.unity.cinemachine", "2.10.5", brain));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		Dictionary<string, EditorRecommendation> editor = new() { ["com.unity.cinemachine"] = new("2021.3.58f1", true, "2.10.3", "2.10.3") };

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), Unity2021, index, null, null, editor));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Version).IsEqualTo("2.10.3");
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.Inferred);
			await Assert.That(decision.Reason).Contains("Unity 2021.3.58f1 recommends");
			await Assert.That(decision.Reason).Contains("accepts version 2.10.3 or newer");
		}
	}

	[Test]
	public async Task MinimumOfAnotherEditorReleaseIsOnlyAPreference()
	{
		string[] brain = ["Cinemachine", "Cinemachine", "CinemachineBrain", GuidA];
		PackageScriptIndex index = Index(Set("com.unity.cinemachine", "2.8.9", brain), Set("com.unity.cinemachine", "2.10.3", brain));
		ScriptIdentity used = new("Cinemachine", "Cinemachine", "CinemachineBrain");
		// The closest editor release is newer than the game's, so its minimum may not have applied to the game.
		Dictionary<string, EditorRecommendation> editor = new() { ["com.unity.cinemachine"] = new("2021.3.58f1", false, "2.8.9", "2.10.3") };

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Cinemachine"] = "com.unity.cinemachine" }, Scripts(used), UnityVersion.Parse("2021.3.20f1"), index, null, null, editor));

		await Assert.That(decision.Version).IsEqualTo("2.8.9");
	}

	[Test]
	public async Task RestoredPackageIsNotOlderThanAnotherRestoredPackageRequires()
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
		using (Assert.Multiple())
		{
			// 1.0.0 is the default for 2021.3, but the restored TextMeshPro needs 1.2.0.
			await Assert.That(ugui.Version).IsEqualTo("1.2.0");
			await Assert.That(ugui.Reason).Contains("com.unity.textmeshpro 3.0.6 requires com.unity.ugui 1.2.0 or newer");
			await Assert.That(plan.Dependencies).Contains(new KeyValuePair<string, string>("com.unity.ugui", "1.2.0"));
		}
	}

	[Test]
	public async Task PackageIsLeftToThePackageManagerWhenNoRequiredVersionIsKnown()
	{
		string[] text = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		PackageScriptSet tmp = Set("com.unity.textmeshpro", "3.0.6", text);
		tmp.Dependencies = new() { ["com.unity.ugui"] = "1.5.0" };
		PackageScriptIndex index = Index(tmp, Set("com.unity.ugui", "1.0.0", ["UnityEngine.UI", "UnityEngine.UI", "Image", GuidB]));
		Dictionary<string, string> assemblies = new() { ["Unity.TextMeshPro"] = "com.unity.textmeshpro", ["UnityEngine.UI"] = "com.unity.ugui" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI"), new("UnityEngine.UI", "UnityEngine.UI", "Image")), Unity2021, index);

		PackageDecision ugui = plan.Decisions.Single(d => d.PackageName == "com.unity.ugui");
		using (Assert.Multiple())
		{
			await Assert.That(ugui.Restored).IsTrue();
			await Assert.That(ugui.InManifest).IsFalse();
			await Assert.That(plan.Dependencies.Select(p => p.Key)).IsEquivalentTo(new[] { "com.unity.textmeshpro" }, CollectionOrdering.Matching);
			await Assert.That(plan.TryGetScriptByGuid(UnityGuid.Parse(GuidB), out _)).IsTrue();
		}
	}

	[Test]
	public async Task PackageIsNotRestoredWhenItsDependencyKeepsExportedAssemblies()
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

		using (Assert.Multiple())
		{
			await Assert.That(plan.IsRestored("UnityEngine.UI")).IsFalse();
			await Assert.That(plan.IsRestored("Unity.TextMeshPro")).IsFalse();
			await Assert.That(plan.Decisions.Single(d => d.PackageName == "com.unity.textmeshpro").Reason).Contains("depends on com.unity.ugui");
			await Assert.That(plan.Dependencies).IsEmpty();
			await Assert.That(plan.RestoredScriptCount).IsZero();
		}
	}

	[Test]
	public async Task UnusedDependencyIsRestoredWithThePackageThatNeedsIt()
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
		using (Assert.Multiple())
		{
			await Assert.That(plan.IsRestored("Unity.TextMeshPro")).IsTrue();
			await Assert.That(ugui.Restored).IsTrue();
			await Assert.That(ugui.InManifest).IsFalse().Because("the Package Manager installs it as a dependency");
			await Assert.That(ugui.Reason).Contains("com.unity.textmeshpro depends on this package");
		}
	}

	[Test]
	public async Task DependencyTheGameOnlyNamesDoesNotKeepThePackageFromBeingRestored()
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
		using (Assert.Multiple())
		{
			await Assert.That(withAssembly.IsRestored("Cinemachine")).IsFalse().Because("the game's UnityEngine.TestRunner would be exported next to the package's");
			await Assert.That(namesOnly.IsRestored("Cinemachine")).IsTrue();
			await Assert.That(namesOnly.Dependencies.Select(p => p.Key)).IsEquivalentTo(new[] { "com.unity.cinemachine" }, CollectionOrdering.Matching);
			await Assert.That(testFramework.Restored).IsTrue();
			await Assert.That(testFramework.InManifest).IsFalse().Because("the Package Manager installs it as a dependency");
			await Assert.That(testFramework.Reason).Contains("The game contains none of its assemblies");
		}
	}

	[Test]
	public async Task DependencyRestoredForAPackageThatIsNotRestoredIsReleased()
	{
		// A needs B and C. B is restored for A, then C turns out not to be restorable, so A is not restored either.
		// B must then be exported again, because nothing would install it.
		PackageScriptSet a = Set("com.example.a", "1.0.0", ["Example.A", "A", "AScript", GuidA]);
		a.Dependencies = new() { ["com.example.b"] = "1.0.0", ["com.example.c"] = "1.0.0" };
		PackageScriptIndex index = Index(a, Set("com.example.b", "1.0.0", ["Example.B", "B", "BScript", GuidB]), Set("com.example.c", "1.0.0", ["Example.C", "C", "CScript", GuidC]));
		Dictionary<string, string> assemblies = new() { ["Example.A"] = "com.example.a", ["Example.B"] = "com.example.b", ["Example.C"] = "com.example.c" };

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			assemblies, Scripts(new("Example.A", "A", "AScript"), new("Example.C", "C", "Unknown")), Unity2021, index);

		using (Assert.Multiple())
		{
			await Assert.That(plan.IsRestored("Example.A")).IsFalse();
			await Assert.That(plan.IsRestored("Example.B")).IsFalse().Because("nothing would install it");
			await Assert.That(plan.IsRestored("Example.C")).IsFalse();
			await Assert.That(plan.Dependencies).IsEmpty();
		}
	}

	[Test]
	public async Task PackageWhoseUnknownDependencyProbablyDefinesAGameAssemblyIsNotRestored()
	{
		// This index does not describe light-transport, but the game's Unity.Rendering.LightTransport.Runtime is exported as before:
		// restoring the core package would make the Package Manager install a second copy of it.
		// (The embedded index describes light-transport; see PackageIndexCoverageTests.)
		PackageScriptSet core = Set("com.unity.render-pipelines.core", "17.0.4", ["Unity.RenderPipelines.Core.Runtime", "UnityEngine.Rendering", "Volume", GuidA]);
		core.Dependencies = new() { ["com.unity.rendering.light-transport"] = "1.0.1", ["com.unity.modules.physics"] = "1.0.0" };
		PackageScriptIndex index = Index(core);
		Dictionary<string, string> assemblies = new() { ["Unity.RenderPipelines.Core.Runtime"] = "com.unity.render-pipelines.core" };
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> used = Scripts(new ScriptIdentity("Unity.RenderPipelines.Core.Runtime", "UnityEngine.Rendering", "Volume"));

		PackageRestorationPlan withAssembly = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index,
			unattributedAssemblies: ["Unity.Multiplayer.Center.Common", "Unity.Rendering.LightTransport.Runtime"]);
		PackageRestorationPlan without = PackageRestorationPlanner.Create(assemblies, used, Unity2021, index,
			unattributedAssemblies: ["Unity.Multiplayer.Center.Common", "UnityEngine.PhysicsModule"]);

		using (Assert.Multiple())
		{
			await Assert.That(withAssembly.IsRestored("Unity.RenderPipelines.Core.Runtime")).IsFalse();
			await Assert.That((await Single(withAssembly)).Reason).Contains("Unity.Rendering.LightTransport.Runtime");
			await Assert.That(without.IsRestored("Unity.RenderPipelines.Core.Runtime")).IsTrue().Because("unrelated assemblies and engine modules do not matter");
		}
	}

	[Test]
	public async Task PackageTheGameOnlyNamesIsNotRestoredOnItsOwn()
	{
		PackageScriptIndex index = Index(Set("com.unity.test-framework", "1.1.33", ["UnityEditor.TestRunner", "UnityEditor.TestTools", "TestRunnerWindow", GuidB]));
		Dictionary<string, string> assemblies = new() { ["UnityEngine.TestRunner"] = "com.unity.test-framework" };

		// Decompiled mode restores unused packages, but this one would replace nothing.
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index, restoreUnusedPackages: true, absentAssemblies: ["UnityEngine.TestRunner"]);

		PackageDecision decision = await Single(plan);
		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsFalse();
			await Assert.That(decision.Reason).Contains("contains none of the package's assemblies");
			await Assert.That(plan.Dependencies).IsEmpty();
		}
	}

	[Test]
	public async Task UnusedPackageKeepsTheGameAssembliesUnlessRequested()
	{
		PackageScriptIndex index = Index(Set("com.unity.mathematics", "1.2.6", ["Unity.Mathematics", "Unity.Mathematics", "math", GuidA]));
		Dictionary<string, string> assemblies = new() { ["Unity.Mathematics"] = "com.unity.mathematics" };

		PackageRestorationPlan exported = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index);
		PackageRestorationPlan restored = PackageRestorationPlanner.Create(assemblies, Scripts(), Unity2021, index, restoreUnusedPackages: true);

		using (Assert.Multiple())
		{
			await Assert.That(exported.IsRestored("Unity.Mathematics")).IsFalse();
			await Assert.That(exported.Dependencies).IsEmpty();
			await Assert.That(restored.IsRestored("Unity.Mathematics")).IsTrue();
			await Assert.That(restored.Dependencies).IsEquivalentTo(new[] { new KeyValuePair<string, string>("com.unity.mathematics", "1.2.6") }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task PackageIsNotRestoredWhenAnAssemblyIsNotPartOfIt()
	{
		string[] script = ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA];
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", script));
		Dictionary<string, string> assemblies = new() { ["Unity.Timeline"] = "com.unity.timeline", ["Unity.Timeline.Custom"] = "com.unity.timeline" };

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			assemblies, Scripts(new ScriptIdentity("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset")), Unity2021, index));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsFalse();
			await Assert.That(decision.Reason).Contains("Unity.Timeline.Custom");
		}
	}

	[Test]
	public async Task PrecompiledAssembliesOfAPackageCount()
	{
		PackageScriptSet set = Set("com.unity.nuget.newtonsoft-json", "3.2.1");
		set.PrecompiledAssemblies = ["Newtonsoft.Json"];
		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Newtonsoft.Json"] = "com.unity.nuget.newtonsoft-json" }, Scripts(), Unity2021, Index(set), restoreUnusedPackages: true);
		await Assert.That(plan.IsRestored("Newtonsoft.Json")).IsTrue();
	}

	[Test]
	[Arguments("UnityEngine.UnityConsentModule", ScriptOwnership.UnityBuiltIn)]
	[Arguments("__Generated", ScriptOwnership.UnityBuiltIn)]
	[Arguments("Unity.XR.Interaction.Toolkit.Samples.StarterAssets", ScriptOwnership.GameSource)]
	[Arguments("UnityEngine.XR.LegacyInputHelpers", ScriptOwnership.UnityPackage)]
	public async Task SpecialAssembliesAreClassified(string name, ScriptOwnership expected)
	{
		await Assert.That(ScriptAssemblyClassifier.Classify(name, null, new Dictionary<string, UnityGuid>(), Unity2021)).IsEqualTo(expected);
	}

	[Test]
	[Arguments("[]")]
	[Arguments("null")]
	[Arguments("{ \"name\": 5 }")]
	[Arguments("not json")]
	public async Task MalformedPackageJsonIsIgnored(string packageJson)
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", "BrokenPackage_" + Guid.NewGuid().ToString("N"));
		try
		{
			Write(root, "package.json", packageJson);
			await Assert.That(PackageFolderScanner.Scan(root)).IsNull();
		}
		finally
		{
			Directory.Delete(root, true);
		}
	}

	[Test]
	public async Task PackageArchiveIsScannedLikeAFolder()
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

			await Assert.That(set).IsNotNull();
			using (Assert.Multiple())
			{
				await Assert.That(set!.Version).IsEqualTo("1.2.3");
				await Assert.That(set.Scripts).IsEquivalentTo(new[] { new[] { "Example.Widgets", "Example.Widgets", "Spinner", GuidA } }, RowComparer, CollectionOrdering.Matching);
				await Assert.That(set.Dependencies).IsEquivalentTo(new Dictionary<string, string> { ["com.unity.ugui"] = "1.0.0" });
				await Assert.That(PackageLocations.TryGetArchiveVersion(archive, "com.example.widgets", out string? version)).IsTrue();
				await Assert.That(version).IsEqualTo("1.2.3");
				await Assert.That(PackageLocations.TryGetArchiveVersion(archive, "com.example", out _)).IsFalse();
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
	public async Task PackageWithAnUnknownScriptIsNotRestored()
	{
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA]));
		ScriptIdentity known = new("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset");
		ScriptIdentity unknown = new("Unity.Timeline", "UnityEngine.Timeline", "ModifiedTrack");

		PackageRestorationPlan plan = PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Timeline"] = "com.unity.timeline" }, Scripts(known, unknown), Unity2021, index);

		PackageDecision decision = await Single(plan);
		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsFalse();
			await Assert.That(decision.UnresolvedScripts).IsEquivalentTo(new[] { "UnityEngine.Timeline.ModifiedTrack (Unity.Timeline)" }, CollectionOrdering.Matching);
			await Assert.That(plan.IsRestored("Unity.Timeline")).IsFalse();
			await Assert.That(plan.RestoredScriptCount).IsZero();
			await Assert.That(plan.Dependencies).IsEmpty();
		}
	}

	[Test]
	public async Task PackageWithoutKnownVersionsIsNotRestored()
	{
		ScriptIdentity used = new("Unity.Splines", "UnityEngine.Splines", "SplineContainer");
		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Splines"] = "com.unity.splines" }, Scripts(used), Unity2021, Index()));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Restored).IsFalse();
			await Assert.That(decision.Version).IsNull();
			await Assert.That(decision.VersionEvidence).IsEqualTo(PackageVersionEvidence.None);
			await Assert.That(decision.UnresolvedScripts).Count().IsEqualTo(1);
		}
	}

	[Test]
	public async Task VersionsForNewerEditorsAreNotConsidered()
	{
		string[] script = ["Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset", GuidA];
		PackageScriptSet newer = Set("com.unity.timeline", "1.8.7", script);
		newer.Unity = "2023.1";
		PackageScriptIndex index = Index(Set("com.unity.timeline", "1.6.5", script), newer);
		ScriptIdentity used = new("Unity.Timeline", "UnityEngine.Timeline", "TimelineAsset");

		PackageDecision decision = await Single(PackageRestorationPlanner.Create(
			new Dictionary<string, string> { ["Unity.Timeline"] = "com.unity.timeline" }, Scripts(used), Unity2021, index));

		using (Assert.Multiple())
		{
			await Assert.That(decision.Version).IsEqualTo("1.6.5");
			await Assert.That(decision.Candidates.Select(c => c.Version)).IsEquivalentTo(new[] { "1.6.5" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task BuiltInCopiesWithoutAMinimumAreOnlyConsideredForTheirEditorsAndNewer()
	{
		// The built-in packages of recent editors leave the minimum Unity version out of package.json.
		string[] script = ["Unity.Collections", "Unity.Collections", "NativeList", GuidA];
		PackageScriptSet registry = Set("com.unity.collections", "2.6.7", script);
		registry.Unity = "2022.3";
		PackageScriptSet unity7 = Set("com.unity.collections", "7.0.0", script);
		unity7.Editors = ["7000.0.0a23"];
		PackageScriptSet unity6 = Set("com.unity.collections", "6.6.0", script);
		unity6.Editors = ["6000.6.0f1", "7000.0.0a23"];
		PackageScriptIndex index = Index(registry, unity6, unity7);
		Dictionary<string, string> assemblies = new() { ["Unity.Collections"] = "com.unity.collections" };
		Dictionary<string, IReadOnlyCollection<ScriptIdentity>> used = Scripts(new ScriptIdentity("Unity.Collections", "Unity.Collections", "NativeList"));

		PackageDecision olderGame = await Single(PackageRestorationPlanner.Create(assemblies, used, UnityVersion.Parse("6000.0.67f1"), index));
		PackageDecision sameMinor = await Single(PackageRestorationPlanner.Create(assemblies, used, UnityVersion.Parse("6000.6.2f1"), index));

		using (Assert.Multiple())
		{
			await Assert.That(olderGame.Candidates.Select(c => c.Version)).IsEquivalentTo(new[] { "2.6.7" }, CollectionOrdering.Matching);
			await Assert.That(sameMinor.Candidates.Select(c => c.Version)).IsEquivalentTo(new[] { "2.6.7", "6.6.0" }, CollectionOrdering.Matching);
		}
	}

	[Test]
	public async Task PlansAreDeterministic()
	{
		string[] a = ["Unity.TextMeshPro", "TMPro", "TextMeshProUGUI", GuidA];
		string[] b = ["Unity.TextMeshPro", "TMPro", "TMP_Dropdown", GuidB];
		ScriptIdentity[] used = [new("Unity.TextMeshPro", "TMPro", "TMP_Dropdown"), new("Unity.TextMeshPro", "TMPro", "TextMeshProUGUI")];
		async Task<string> Describe(PackageScriptSet[] sets, ScriptIdentity[] scripts)
		{
			PackageRestorationPlan plan = PackageRestorationPlanner.Create(
				new Dictionary<string, string> { ["Unity.TextMeshPro"] = "com.unity.textmeshpro" }, Scripts(scripts), Unity2021, Index(sets));
			PackageDecision d = await Single(plan);
			return $"{d.Version}|{d.VersionEvidence}|{d.Reason}|{string.Join(",", d.Candidates)}";
		}

		string first = await Describe([Set("com.unity.textmeshpro", "3.0.6", a, b), Set("com.unity.textmeshpro", "3.0.9", a, b)], used);
		string second = await Describe([Set("com.unity.textmeshpro", "3.0.9", a, b), Set("com.unity.textmeshpro", "3.0.6", a, b)], used.Reverse().ToArray());
		await Assert.That(second).IsEqualTo(first);
	}

	[Test]
	public async Task ScriptsWithoutNamespaceMatchByAssemblyAndClass()
	{
		PackageScriptSet set = Set("com.unity.textmeshpro", "3.0.6",
			["Unity.TextMeshPro", "TMPro", "TMP_Vertex", GuidA],
			["Unity.TextMeshPro", "TMPro", "Shared", GuidB],
			["Unity.TextMeshPro", "TMPro.Other", "Shared", GuidC]);

		using (Assert.Multiple())
		{
			// Unity leaves the namespace empty for files whose class is a struct, interface or enum.
			await Assert.That(set.TryGetGuid("Unity.TextMeshPro", "", "TMP_Vertex", out string? guid, out bool assemblyMatched)).IsTrue();
			await Assert.That(guid).IsEqualTo(GuidA);
			await Assert.That(assemblyMatched).IsTrue();
			// Ambiguous in the assembly
			await Assert.That(set.TryGetGuid("Unity.TextMeshPro", "", "Shared", out _, out _)).IsFalse();
			// A renamed assembly is matched by namespace and class only.
			await Assert.That(set.TryGetGuid("TextMeshPro", "TMPro", "TMP_Vertex", out _, out assemblyMatched)).IsTrue();
			await Assert.That(assemblyMatched).IsFalse();
			await Assert.That(set.TryGetGuid("Unity.TextMeshPro", "TMPro", "Missing", out _, out _)).IsFalse();
		}
	}

	[Test]
	public async Task IndexKeepsSameVersionContentsAndPutsLocalCopiesFirst()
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

		// The index must return the added sets themselves, so they are compared by reference.
		IEqualityComparer<PackageScriptSet> sameInstance = ReferenceEqualityComparer.Instance;
		await Assert.That(versions).IsEquivalentTo(new[] { older, localAgain, embeddedA, embeddedB }, sameInstance, CollectionOrdering.Matching);
	}

	[Test]
	[Arguments("1.0.0-preview.12", "1.0.0", -1)]
	[Arguments("2.10.3", "2.8.9", 1)]
	[Arguments("3.0.6", "3.0.6", 0)]
	[Arguments("1.2", "1.2.0", 0)]
	[Arguments("1.0.0-pre.2", "1.0.0-pre.1", 1)]
	[Arguments("1.0.0-preview.9", "1.0.0-preview.12", -1)]
	[Arguments("1.0.0-exp.4", "1.0.0-exp.4.1", -1)]
	public async Task PackageVersionsCompareNumerically(string a, string b, int expected)
	{
		await Assert.That(Math.Sign(PackageScriptIndex.ComparePackageVersions(a, b))).IsEqualTo(expected);
	}

	[Test]
	[Arguments(@"C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Data\Resources\PackageManager\BuiltInPackages\com.unity.ugui", "2022.3.62f3")]
	[Arguments(@"D:\Unity\6000.0.79f1\Editor\Data\Resources\PackageManager\BuiltInPackages\com.unity.ugui", "6000.0.79f1")]
	[Arguments("/Applications/Unity/Hub/Editor/2021.3.45f1/Unity.app/Contents/Resources/PackageManager/BuiltInPackages/com.unity.ugui", "2021.3.45f1")]
	[Arguments(@"C:\Users\me\AppData\Local\Unity\cache\packages\packages.unity.com\com.unity.textmeshpro@3.0.6", null)]
	public async Task EditorVersionIsReadFromBuiltInPackageFolders(string folder, string? expected)
	{
		bool found = PackageLocations.TryGetEditorVersion(folder, out string? version);
		using (Assert.Multiple())
		{
			await Assert.That(found).IsEqualTo(expected is not null);
			await Assert.That(version).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task BundlingEditorIsFoundForTheSameMinorVersion()
	{
		PackageScriptSet set = Set("com.unity.ugui", "1.0.0");
		set.Editors = ["2022.3.10f1", "2022.3.62f3", "2021.3.58f1"];

		using (Assert.Multiple())
		{
			await Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2022.3.62f3"), out bool exact)).IsEqualTo("2022.3.62f3");
			await Assert.That(exact).IsTrue();
			await Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2022.3.50f1"), out exact)).IsEqualTo("2022.3.62f3");
			await Assert.That(exact).IsFalse();
			await Assert.That(set.FindBundlingEditor(UnityVersion.Parse("2023.1.0f1"), out _)).IsNull();
		}
	}

	[Test]
	public async Task CatalogMapsAssembliesToPackages()
	{
		using (Assert.Multiple())
		{
			await Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", Unity2021)).IsEqualTo("com.unity.textmeshpro");
			await Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", UnityVersion.Parse("2023.2.0f1"))).IsEqualTo("com.unity.ugui");
			await Assert.That(KnownPackageCatalog.GetPackageName("Unity.TextMeshPro", UnityVersion.Parse("6000.0.79f1"))).IsEqualTo("com.unity.ugui");
			await Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.UI", UnityVersion.Parse("2019.1.0f1"))).IsNull();
			await Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.UI", UnityVersion.Parse("2019.2.0f1"))).IsEqualTo("com.unity.ugui");
			await Assert.That(KnownPackageCatalog.GetPackageName("Unity.InputSystem.ForUI", Unity2021)).IsEqualTo("com.unity.inputsystem");
			await Assert.That(KnownPackageCatalog.GetPackageName("Unity.Services.Core.Analytics", Unity2021)).IsEqualTo("com.unity.services.core");
			await Assert.That(KnownPackageCatalog.GetPackageName("UnityEngine.Purchasing.Stores", Unity2021)).IsEqualTo("com.unity.purchasing");
			await Assert.That(KnownPackageCatalog.GetPackageName("Purchasing.Common", Unity2021)).IsEqualTo("com.unity.purchasing");
			await Assert.That(KnownPackageCatalog.GetPackageName("Assembly-CSharp", Unity2021)).IsNull();
			await Assert.That(KnownPackageCatalog.GetDefaultVersion("com.unity.textmeshpro", Unity2021, "Unity.TextMeshPro")).IsEqualTo("3.0.6");
			await Assert.That(KnownPackageCatalog.GetDefaultVersion("com.unity.cinemachine", UnityVersion.Parse("6000.0.79f1"), "Unity.Cinemachine")).IsEqualTo("3.1.2");
			await Assert.That(KnownPackageCatalog.IsEditorBundled("com.unity.ugui", Unity2021)).IsTrue();
			await Assert.That(KnownPackageCatalog.IsEditorBundled("com.unity.textmeshpro", Unity2021)).IsFalse();
		}
	}

	[Test]
	public async Task AssembliesAreClassifiedByNameAndMetadata()
	{
		Dictionary<string, UnityGuid> engine = new() { ["UnityEngine.CoreModule"] = UnityGuid.Parse(GuidA) };

		using (Assert.Multiple())
		{
			await Assert.That(ScriptAssemblyClassifier.Classify("UnityEngine.CoreModule", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.UnityBuiltIn);
			await Assert.That(ScriptAssemblyClassifier.Classify("Assembly-CSharp", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.GameSource);
			await Assert.That(ScriptAssemblyClassifier.Classify("Assembly-CSharp-firstpass", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.GameSource);
			await Assert.That(ScriptAssemblyClassifier.Classify("Unity.TextMeshPro", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.UnityPackage);
			await Assert.That(ScriptAssemblyClassifier.Classify("Unity.SomethingNew", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.UnityPackage);
			await Assert.That(ScriptAssemblyClassifier.Classify("DOTween", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.KnownThirdParty);
			await Assert.That(ScriptAssemblyClassifier.Classify("System.Memory", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.Framework);
			await Assert.That(ScriptAssemblyClassifier.Classify("Game.Core", null, engine, Unity2021)).IsEqualTo(ScriptOwnership.GameSource);
			await Assert.That(ScriptAssemblyClassifier.Classify("Game.Core", CreateAssembly("Game.Core", new Version(0, 0, 0, 0)), engine, Unity2021)).IsEqualTo(ScriptOwnership.GameSource);
			// A versioned assembly was built outside Unity: a precompiled plugin.
			await Assert.That(ScriptAssemblyClassifier.Classify("Vendor.Widgets", CreateAssembly("Vendor.Widgets", new Version(2, 4, 1, 0)), engine, Unity2021)).IsEqualTo(ScriptOwnership.UnknownExternal);
		}
	}

	[Test]
	public async Task DeclaredVersionsAreReadFromConstantsAndStaticConstructors()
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

		await Assert.That(PackageVersionProbe.FindDeclaredVersions(assembly)).IsEquivalentTo(new[] { "1.7.0", "1.7.0-pre.1" }, CollectionOrdering.Matching);
	}

	[Test]
	public async Task NamespaceOfTheFileClassIsFound()
	{
		using (Assert.Multiple())
		{
			await Assert.That(PackageFolderScanner.FindNamespace("namespace A.B;\npublic class C { }\n", "C")).IsEqualTo("A.B");
			await Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    namespace B\n    {\n        public sealed class C : X { }\n    }\n}\n", "C")).IsEqualTo("A.B");
			await Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class X { }\n}\npublic class C { }\n", "C")).IsEqualTo("");
			await Assert.That(PackageFolderScanner.FindNamespace("// namespace Fake\nnamespace Real\n{\n    class C { }\n}\n", "C")).IsEqualTo("Real");
			await Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class X { string s = \"class C\"; }\n}\nnamespace B\n{\n    struct C { }\n}\n", "C")).IsEqualTo("B");
			await Assert.That(PackageFolderScanner.FindNamespace("namespace A\n{\n    class CC { }\n}\n", "C")).IsEqualTo("A");
		}
	}

	[Test]
	public async Task PackageFolderScanReadsRuntimeScriptsOnly()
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

			await Assert.That(set).IsNotNull();
			using (Assert.Multiple())
			{
				await Assert.That(set!.Name).IsEqualTo("com.example.widgets");
				await Assert.That(set.Version).IsEqualTo("1.2.3");
				await Assert.That(set.Unity).IsEqualTo("2021.3");
				await Assert.That(set.Editors).IsNull();
				await Assert.That(set.Assemblies).IsEquivalentTo(new[] { "Example.Widgets" }, CollectionOrdering.Matching);
				await Assert.That(set.Scripts).IsEquivalentTo(new[]
				{
					new[] { "Example.Widgets", "Example.Widgets", "Spinner", GuidA },
					new[] { "Example.Widgets", "Example.Widgets.Data", "Range", GuidB },
				}, RowComparer, CollectionOrdering.Matching);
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
