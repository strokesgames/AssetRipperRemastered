using AssetRipper.Export.Tests.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests that <see cref="ScriptProjectReader"/> divides a project into the same assemblies as Unity.
/// </summary>
internal class ScriptProjectReaderTests
{
	private const string Settings = "%YAML 1.1\n--- !u!129 &1\nPlayerSettings:\n  allowUnsafeCode: 1\n  apiCompatibilityLevelPerPlatform: {}\n  apiCompatibilityLevel: 3\n";

	[Test]
	public async Task ScriptsBelongToTheNearestDefinition()
	{
		using FakeProject project = new();
		project.AddDefinition("Assets/Scripts/Outer/Outer.asmdef", "Outer");
		project.Add("Assets/Scripts/Outer/A.cs");
		project.Add("Assets/Scripts/Outer/Deep/Editor/B.cs");
		project.AddDefinition("Assets/Scripts/Outer/Inner/Other.asmdef", "Inner");
		project.Add("Assets/Scripts/Outer/Inner/Deep/C.cs");
		project.AddDefinition("Assets/Scripts/Empty/Empty.asmdef", "Empty");
		project.Add("Assets/Scripts/Assembly-CSharp/D.cs");
		project.Add("Assets/Scripts/Assembly-CSharp/Game/Editor/E.cs");
		project.Add("Assets/Editor/AssetRipperPatches/MadeByTheExport.cs");
		project.Add("Assets/plugins/Assembly-CSharp-firstpass/F.CS");
		project.Add("Assets/Plugins2/G.cs");
		project.Add("Assets/.hidden/H.cs");
		project.Add("Assets/Samples~/I.cs");
		project.Add("Assets/StreamingAssets/Mods/J.cs");
		project.Add("Packages/K.cs");

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join('\n', result.Assemblies.Select(assembly => $"{assembly.Name}: {string.Join(' ', assembly.Sources)}"))).IsEqualTo("""
				Assembly-CSharp: Assets/Plugins2/G.cs Assets/Scripts/Assembly-CSharp/D.cs
				Assembly-CSharp-Editor: Assets/Editor/AssetRipperPatches/MadeByTheExport.cs Assets/Scripts/Assembly-CSharp/Game/Editor/E.cs
				Assembly-CSharp-firstpass: Assets/plugins/Assembly-CSharp-firstpass/F.CS
				Inner: Assets/Scripts/Outer/Inner/Deep/C.cs
				Outer: Assets/Scripts/Outer/A.cs Assets/Scripts/Outer/Deep/Editor/B.cs
				""".ReplaceLineEndings("\n"));
			await Assert.That(result.Assemblies[3].DefinitionFile).IsEqualTo("Assets/Scripts/Outer/Inner/Other.asmdef");
			await Assert.That(result.Assemblies[0].DefinitionFile).IsNull();
			await Assert.That(result.Notes.Single()).StartsWith("Assets/Scripts/Assembly-CSharp/Game/Editor/E.cs is in a folder with the name Editor.");
		}
	}

	[Test]
	public async Task DefinitionsOnlyGetWhatTheyNameAndTheUserInterface()
	{
		using FakeProject project = new();
		AddAssembly("UnityEngine.UI", "Below");
		AddAssembly("Below");
		AddAssembly("First", "Below", "NotHere", "First", "Assembly-CSharp");
		AddAssembly("Second", "First");
		project.Add("Assets/Scripts/Assembly-CSharp/A.cs");
		project.Add("Assets/Scripts/Assembly-CSharp/Editor/B.cs");
		project.Add("Assets/Plugins/Assembly-CSharp-firstpass/C.cs");

		ScriptProject result = Read(project);

		await Assert.That(string.Join('\n', result.Assemblies.Select(assembly => $"{assembly.Name}: {string.Join(' ', assembly.References)}"))).IsEqualTo("""
			Assembly-CSharp: Assembly-CSharp-firstpass Below First Second UnityEngine.UI
			Assembly-CSharp-Editor: Assembly-CSharp Assembly-CSharp-firstpass Below First Second UnityEngine.UI
			Assembly-CSharp-firstpass: Below First Second UnityEngine.UI
			Below: 
			First: Below UnityEngine.UI
			Second: First UnityEngine.UI
			UnityEngine.UI: Below
			""".ReplaceLineEndings("\n"));

		void AddAssembly(string name, params string[] references)
		{
			project.AddDefinition($"Assets/Scripts/{name}/{name}.asmdef", name, references);
			project.Add($"Assets/Scripts/{name}/{name}.cs");
		}
	}

	[Test]
	[Arguments(null, false, false)]
	[Arguments("  apiCompatibilityLevel: 3\n  allowUnsafeCode: 1\n", true, true)]
	[Arguments("  apiCompatibilityLevel: 6\r\n  allowUnsafeCode: 0\r\n", false, false)]
	[Arguments("  allowUnsafeCode: 1\n", true, true)]
	[Arguments("  apiCompatibilityLevelPerPlatform:\n    Android: 3\n    Standalone: 6\n  apiCompatibilityLevel: 3\n", false, false)]
	[Arguments("  apiCompatibilityLevelPerPlatform:\n    Android: 6\n  other:\n    Standalone: 6\n  apiCompatibilityLevel: 3\n", true, false)]
	public async Task SettingsOfTheProjectCount(string? settings, bool usesNetFramework, bool allowsUnsafeCode)
	{
		using FakeProject project = new();
		project.Add("ProjectSettings/ProjectVersion.txt", "m_EditorVersion: 2022.3.62f3\nm_EditorVersionWithRevision: 2022.3.62f3 (96770f904ca7)\n");
		project.Add("Assets/A.cs");
		project.AddDefinition("Assets/B/B.asmdef", "B");
		project.Add("Assets/B/B.cs");
		if (settings is not null)
		{
			project.Add("ProjectSettings/ProjectSettings.asset", $"PlayerSettings:\n{settings}");
		}

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(result.UnityVersion).IsEqualTo("2022.3.62f3");
			await Assert.That(result.UsesNetFramework).IsEqualTo(usesNetFramework);
			await Assert.That(result.Assemblies[0].AllowsUnsafeCode).IsEqualTo(allowsUnsafeCode);
			await Assert.That(result.Assemblies[1].AllowsUnsafeCode).IsTrue().Because("the definition says so itself");
		}
	}

	[Test]
	public async Task OnlyManagedLibrariesOfTheProjectCount()
	{
		using FakeProject project = new();
		project.AddLibrary("Assets/Plugins/Managed.dll");
		project.Add("Assets/Plugins/x86_64/Native.dll", "MZ");
		project.AddLibrary("Assets/StreamingAssets/Mod.dll");

		await Assert.That(Read(project).Libraries).IsEquivalentTo(["Assets/Plugins/Managed.dll"]);
	}

	[Test]
	public async Task AssembliesOfPackagesAreThoseThatNobodyElseHas()
	{
		using FakeProject project = new();
		project.Add("ProjectSettings/ProjectSettings.asset", Settings);
		project.AddDefinition("Assets/B/B.asmdef", "B", "Unity.Timeline");
		project.Add("Assets/B/B.cs");
		project.Add("Assets/A.cs");
		project.AddLibrary("Assets/Plugins/Library.dll");
		project.AddGameAssemblies("Assembly-CSharp", "B", "Library", "Unity.Timeline", "Unity.TextMeshPro", "UnityEngine.UI", "UnityEngine.CoreModule", "UnityEngine.GoneModule", "UnityEngine", "mscorlib", "System.Xml", "Mono.Security", "__Generated");
		project.AddManifest("com.unity.modules.physics");
		ScriptProject without = Read(project);

		project.AddManifest("com.unity.modules.vehicles", "com.unity.timeline");
		ScriptProject with = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(without.Packages).IsEmpty();
			await Assert.That(with.Packages).IsEquivalentTo(["Unity.TextMeshPro", "Unity.Timeline", "UnityEngine.UI"]);
			await Assert.That(with.Modules).IsEquivalentTo(["com.unity.modules.vehicles", "com.unity.modules.physics"]);
			await Assert.That(with.Assemblies[0].PackageReferences).IsEquivalentTo(with.Packages);
			await Assert.That(with.Assemblies[1].PackageReferences).IsEquivalentTo(["Unity.Timeline", "UnityEngine.UI"]);
		}
	}

	/// <remarks>
	/// A game could hold a text with such a path and <c>-analyzer:</c> in it, and then its code would run in the compiler.
	/// </remarks>
	[Test]
	public async Task ResponseFilesOfTheProjectAreNotUsedButNamed()
	{
		using FakeProject project = new();
		project.Add("Assets/A.cs");
		project.Add("Assets/csc.rsp", "-r:Mono.Security.dll\n-analyzer:Assets/Bad.dll\n");
		project.Add("Assets/B/mcs.rsp", "-unsafe");
		project.Add("Assets/B/B.asmref", "{ \"reference\": \"A\" }");

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(result.Assemblies.Single().FrameworkLibraries).IsEmpty();
			await Assert.That(result.Notes).IsEquivalentTo(
			[
				"Assets/B/B.asmref was not written by the repair, so it was not used. Unity would use it.",
				"Assets/B/mcs.rsp was not written by the repair, so it was not used. Unity would use it.",
				"Assets/csc.rsp was not written by the repair, so it was not used. Unity would use it.",
			]);
		}
	}

	[Test]
	public async Task ResponseFileOfTheRepairOnlyNamesLibraries()
	{
		using FakeProject project = new();
		project.Add("Assets/A.cs");
		project.AddDefinition("Assets/B/B.asmdef", "B");
		project.Add("Assets/B/B.cs");
		project.AddDefinition("Assets/C/C.asmdef", "C");
		project.Add("Assets/C/C.cs");
		project.Files.WriteText("Assets/csc.rsp", "-r:Mono.Security.dll\r\n-r:\"System.Web.dll\"\r\n-r:../Bad.dll\r\n-analyzer:Bad.dll\r\n");
		project.Files.WriteText("Assets/B/csc.rsp", "-r:System.Design.dll\n");

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(result.Assemblies[0].FrameworkLibraries).IsEquivalentTo(["Mono.Security.dll", "System.Web.dll"]);
			await Assert.That(result.Assemblies[1].FrameworkLibraries).IsEquivalentTo(["System.Design.dll"]);
			await Assert.That(result.Assemblies[2].FrameworkLibraries).IsEquivalentTo(["Mono.Security.dll", "System.Web.dll"]).Because("Unity uses the one of the project where there is no other");
			await Assert.That(result.Notes).IsEmpty();
		}
	}

	[Test]
	public async Task ChangesOfTheRepairCount()
	{
		using FakeProject project = new();
		project.AddDefinition("Assets/B/B.asmdef", "B");
		project.Add("Assets/B/B.cs");
		project.AddDefinition("Assets/C/C.asmdef", "C");
		project.Add("Assets/C/C.cs");
		ScriptProjectReader reader = CreateReader(project, out FakeEditor editor);
		using (editor)
		{
			ScriptProject before = reader.Read();
			project.Files.WriteText("Assets/B/B.asmdef", """{ "name": "B", "references": ["C"] }""");
			ScriptProject after = reader.Read();

			using (Assert.Multiple())
			{
				await Assert.That(before.Assemblies[0].References).IsEmpty();
				await Assert.That(after.Assemblies[0].References).IsEquivalentTo(["C"]);
			}
		}
	}

	[Test]
	[Arguments("not json")]
	[Arguments("[]")]
	[Arguments("{ \"references\": [] }")]
	[Arguments("{ \"name\": \"../../Bad\" }")]
	[Arguments("{ \"name\": \"A\\\"\\n-analyzer:Bad.dll\" }")]
	public async Task DefinitionThatUnityCannotUseIsIgnoredAndNamed(string text)
	{
		using FakeProject project = new();
		project.Add("Assets/B/B.asmdef", text);
		project.Add("Assets/B/B.cs");

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(result.Assemblies.Single().Name).IsEqualTo("Assembly-CSharp");
			await Assert.That(result.Notes.Single()).IsEqualTo("Assets/B/B.asmdef is no assembly definition that Unity could use, so it was ignored.");
		}
	}

	[Test]
	public async Task DefinitionsThatNeedEachOtherAreNamed()
	{
		using FakeProject project = new();
		project.AddDefinition("Assets/B/B.asmdef", "B", "C");
		project.Add("Assets/B/B.cs");
		project.AddDefinition("Assets/C/C.asmdef", "C", "B");
		project.Add("Assets/C/C.cs");

		await Assert.That(Read(project).Notes.Single()).IsEqualTo("These assembly definitions need each other, which Unity does not allow: B, C.");
	}

	[Test]
	public async Task EmptyProjectHasNoAssemblies()
	{
		using FakeProject project = new();

		ScriptProject result = Read(project);

		using (Assert.Multiple())
		{
			await Assert.That(result.Assemblies).IsEmpty();
			await Assert.That(result.Modules).IsEmpty();
			await Assert.That(result.UnityVersion).IsEmpty();
		}
	}

	private static ScriptProject Read(FakeProject project)
	{
		ScriptProjectReader reader = CreateReader(project, out FakeEditor editor);
		using (editor)
		{
			return reader.Read();
		}
	}

	private static ScriptProjectReader CreateReader(FakeProject project, out FakeEditor editor)
	{
		editor = FakeEditor.Create("2022.3.62f3");
		return new ScriptProjectReader(project.Files, new EditorReferences(editor.Installation), project.GameAssemblies);
	}
}
