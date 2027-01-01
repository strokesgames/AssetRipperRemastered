using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.Tests.ProjectRepair.Editors;

/// <summary>
/// Tests the exact lists of <see cref="EditorReferences"/>. One library too many or too few gives scripts errors that they do not have in Unity.
/// </summary>
internal class EditorReferencesTests
{
	private const string OldFramework = "MonoBleedingEdge/lib/mono/4.7.1-api";
	private const string Framework = "UnityReferenceAssemblies/unity-4.8-api";
	private const string Graphs = "Managed/UnityEditor.Graphs.dll";
	private const string Pack = "BCLExtensions/TargetingPacks/netstandard2.1/ref/System.IO.Hashing.dll";

	private static readonly string[] NewPack = [Pack];
	private static readonly string[] Net =
	[
		"BCLExtensions/TargetingPacks/net10.0/ref/System.IO.Hashing.dll",
		"DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.11/ref/net10.0/System.Runtime.dll",
	];

	/// <summary>
	/// Everything in the folder of the engine that scripts get in any case.
	/// </summary>
	private static readonly string[] SplitEditor =
	[
		"Managed/UnityEngine/UnityEditor.CoreModule.dll", "Managed/UnityEngine/UnityEditor.dll",
		"Managed/UnityEngine/UnityEngine.CoreModule.dll", "Managed/UnityEngine/UnityEngine.PhysicsModule.dll", "Managed/UnityEngine/UnityEngine.dll",
	];

	public static IEnumerable<Func<(string Version, string[] Framework, string[] Standard, string[] Engine)>> Editors()
	{
		string[] oldEditor =
		[
			"Managed/Unity.Locator.dll", "Managed/UnityEditor.dll", "Managed/UnityEngine/UnityEngine.CoreModule.dll", "Managed/UnityEngine/UnityEngine.PhysicsModule.dll", "Managed/UnityEngine/UnityEngine.dll",
			"UnityExtensions/Unity/GUISystem/UnityEngine.UI.dll", "UnityExtensions/Unity/Timeline/RuntimeEditor/UnityEngine.Timeline.dll",
		];
		yield return () => ("2018.4.36f1", [.. GetFramework(OldFramework, false, false), "MonoBleedingEdge/lib/mono/unityscript/Boo.Lang.dll"], GetStandard("2.0.0"), oldEditor);
		yield return () => ("2020.3.48f1", GetFramework(OldFramework, true, false), GetStandard("2.0.0"), SplitEditor);
		yield return () => ("2021.3.58f1", GetFramework(Framework), GetStandard("2.1.0"), SplitEditor);
		yield return () => ("2022.3.62f3", GetFramework(Framework), GetStandard("2.1.0"), SplitEditor);
		yield return () => ("6000.3.30f1", GetFramework(Framework), GetStandard("2.1.0"), SplitEditor);
		yield return () => ("6000.5.3f1", [.. NewPack, .. GetFramework(Framework)], [.. NewPack, .. GetStandard("2.1.0")], [.. SplitEditor, "Managed/UnityEngine/Unity.Scripting.dll"]);
		yield return () => ("7000.0.0a23", Net, Net, [.. SplitEditor, "Managed/Bootstrap/Unity.Scripting.dll"]);
	}

	[Test]
	[MethodDataSource(nameof(Editors))]
	public async Task ReferencesAreThoseOfUnity(string version, string[] framework, string[] standard, string[] engine)
	{
		using FakeEditor editor = FakeEditor.Create(version);
		EditorReferences references = new(editor.Installation);

		using (Assert.Multiple())
		{
			await Assert.That(editor.ToRelative(references.FindFramework(true))).IsEquivalentTo(framework);
			await Assert.That(editor.ToRelative(references.FindFramework(false))).IsEquivalentTo(standard);
			IReadOnlySet<string> modules = references.FindModules(["com.unity.modules.physics"]);
			await Assert.That(editor.ToRelative(references.FindEngine(modules, false))).IsEquivalentTo((string[])[.. engine, Graphs]);
			await Assert.That(editor.ToRelative(references.FindEngine(modules, true))).IsEquivalentTo(version is "7000.0.0a23" ? (string[])[.. engine, Graphs] : engine);
		}
	}

	[Test]
	public async Task ModuleBringsTheModulesThatItNeeds()
	{
		using FakeEditor editor = FakeEditor.Create("2022.3.62f3");
		EditorReferences references = new(editor.Installation);

		IReadOnlySet<string> modules = references.FindModules(["com.unity.modules.vehicles", "com.unity.ugui", "com.example.other"]);

		using (Assert.Multiple())
		{
			await Assert.That(modules).IsEquivalentTo(["com.unity.modules.vehicles", "com.unity.modules.physics", "com.unity.modules.ui"]);
			await Assert.That(editor.ToRelative(references.FindEngine(modules, true))).IsEquivalentTo((string[])[.. SplitEditor, "Managed/UnityEngine/UnityEngine.VehiclesModule.dll"]);
		}
	}

	[Test]
	public async Task ScriptsForTheEditorGetAllModules()
	{
		using FakeEditor editor = FakeEditor.Create("2022.3.62f3");

		await Assert.That(editor.ToRelative(new EditorReferences(editor.Installation).FindEngine(null, false)))
			.IsEquivalentTo((string[])[.. SplitEditor, Graphs, "Managed/UnityEngine/UnityEngine.VehiclesModule.dll", "Managed/UnityEngine/UnityEngine.WindModule.dll"]);
	}

	[Test]
	[Arguments("2020.3.48f1", "Mono.Security.dll", $"{OldFramework}/Mono.Security.dll")]
	[Arguments("2022.3.62f3", "Mono.Security.dll", $"{Framework}/Mono.Security.dll")]
	[Arguments("2022.3.62f3", "Mono.Other.dll", null)]
	[Arguments("2022.3.62f3", "../../Tools/Unity.SourceGenerators/Unity.SourceGenerators.dll", null)]
	[Arguments("7000.0.0a23", "Mono.Security.dll", null)]
	public async Task AdditionalLibrariesOnlyComeFromTheFramework(string version, string library, string? expected)
	{
		using FakeEditor editor = FakeEditor.Create(version);

		string? path = new EditorReferences(editor.Installation).FindFrameworkLibrary(library);

		await Assert.That(path is null ? null : editor.ToRelative([path]).Single()).IsEqualTo(expected);
	}

	[Test]
	[Arguments("2021.3.58f1")]
	[Arguments("2022.3.62f3", "Tools/Unity.SourceGenerators/Unity.SourceGenerators.dll")]
	[Arguments("6000.3.30f1", "Tools/BuildPipeline/Unity.SourceGenerators/Unity.SourceGenerators.dll")]
	[Arguments("6000.5.3f1", "Tools/BuildPipeline/Unity.SourceGenerators/Unity.SourceGenerators.dll", "Tools/BuildPipeline/Unity.Analyzers.Common/Unity.Analyzers.Common.dll",
		"BCLExtensions/TargetingPacks/netstandard2.1/analyzers/dotnet/roslyn4.0/cs/System.Text.Json.SourceGeneration.dll")]
	[Arguments("7000.0.0a23", "Tools/BuildPipeline/Unity.SourceGenerators/Unity.SourceGenerators.dll", "Tools/BuildPipeline/Unity.Analyzers.Common/Unity.Analyzers.Common.dll",
		"BCLExtensions/TargetingPacks/net10.0/analyzers/dotnet/roslyn4.0/cs/System.Text.Json.SourceGeneration.dll",
		"DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.11/analyzers/dotnet/cs/System.Text.RegularExpressions.Generator.dll")]
	public async Task AnalyzersAreThoseOfTheEditor(string version, params string[] expected)
	{
		using FakeEditor editor = FakeEditor.Create(version);

		await Assert.That(editor.ToRelative(new EditorReferences(editor.Installation).FindAnalyzers())).IsEquivalentTo(expected);
	}

	private static string[] GetFramework(string folder, bool hasCompression = true, bool hasDrawing = true)
	{
		return
		[
			$"{folder}/Facades/System.Runtime.dll", $"{folder}/Facades/netstandard.dll", $"{folder}/System.Core.dll", $"{folder}/System.dll", $"{folder}/mscorlib.dll",
			.. hasCompression ? (string[])[$"{folder}/System.IO.Compression.dll"] : [],
			.. hasDrawing ? (string[])[$"{folder}/System.Drawing.dll"] : [],
		];
	}

	private static string[] GetStandard(string version)
	{
		return
		[
			"NetStandard/Extensions/2.0.0/System.Numerics.Vectors.dll", $"NetStandard/compat/{version}/shims/netfx/mscorlib.dll",
			$"NetStandard/compat/{version}/shims/netstandard/System.IO.dll", $"NetStandard/ref/{version}/netstandard.dll",
		];
	}
}
