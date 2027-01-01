using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// Tests <see cref="AssemblyReferenceRepair"/>, <see cref="FrameworkLibraryRepair"/> and <see cref="ProjectReferences"/>.
/// </summary>
internal class ReferenceRepairTests
{
	private const string Definition = "Assets/Scripts/Assembly-CSharp/Assembly-CSharp.asmdef";
	private const string DefinitionText = "{\n  \"name\": \"Assembly-CSharp\",\n  \"rootNamespace\": \"Game\",\n  \"references\": [\n    \"Lights\"\n  ],\n  \"allowUnsafeCode\": false\n}";
	private const string NetworkSource = "namespace Net { public class Address { public int Port; } }";
	private const string NetworkUser = "public class Door { public int Open() { return new Net.Address().Port; } }";

	/// <summary>
	/// The base type of something that the script uses is in an assembly that the definition does not name.
	/// </summary>
	private static RepairFixture CreateHiddenBase()
	{
		return RepairFixture.Create("public class Door { public int Open(UnityEngine.Peer peer) { return peer.Port; } }",
			"namespace UnityEngine { public class Peer : Net.Address { } }",
			extra: ("Sockets", NetworkSource));
	}

	private static ScriptProject WithDefinition(ScriptProject project, params string[] others)
	{
		return project with
		{
			Assemblies =
			[
				new ScriptAssembly("Assembly-CSharp", Definition, [], ["Lights"], [], false),
				.. others.Select(name => new ScriptAssembly(name, $"Assets/Scripts/{name}/{name}.asmdef", [], [], [], false)),
			],
		};
	}

	[Test]
	public async Task AMissingAssemblyComesIntoTheDefinition()
	{
		using RepairFixture game = CreateHiddenBase();
		game.Context.Project = WithDefinition(game.Context.Project, "Sockets", "Lights");
		game.Files.WriteText(Definition, DefinitionText);

		await Assert.That(game.GetErrorCodes()).Contains("CS0012");
		IReadOnlyList<RepairChange> changes = game.Repair(new AssemblyReferenceRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Files.ReadText(Definition).ReplaceLineEndings("\n")).IsEqualTo(DefinitionText.Replace("\"Lights\"\n", "\"Lights\",\n    \"Sockets\"\n", StringComparison.Ordinal));
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.GetAddedLines("Door.cs")).IsEmpty();
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task ACircleOfAssembliesIsNotMade()
	{
		using RepairFixture game = CreateHiddenBase();
		ScriptProject project = WithDefinition(game.Context.Project, "Lights");
		game.Context.Project = project with
		{
			Assemblies = [.. project.Assemblies, new ScriptAssembly("Sockets", "Assets/Scripts/Sockets/Sockets.asmdef", [], ["Lights"], [], false), new ScriptAssembly("Other", null, [], [], [], false)],
		};
		game.Files.WriteText(Definition, DefinitionText);

		using (Assert.Multiple())
		{
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "Assembly-CSharp", false)).IsNull();
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "Other", false)).IsNull().Because("it has no definition");
			await Assert.That(ProjectReferences.Add(game.Context, "Lights", "Assembly-CSharp", false)).IsNull().Because("Assembly-CSharp uses it");
			await Assert.That(ProjectReferences.Add(game.Context, "Sockets", "Assembly-CSharp", false)).IsNull().Because("there is no file for it");
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "Lights", false)).IsNull().Because("it is there already");
			await Assert.That(game.Files.ReadText(Definition)).IsEqualTo(DefinitionText);
		}
	}

	[Test]
	public async Task ALibraryOfTheFrameworkComesIntoTheResponseFile()
	{
		using RepairFixture game = RepairFixture.Create(NetworkUser, extra: ("Mono.Security", NetworkSource));
		game.Context.Libraries.Add("Net", "Mono.Security");
		game.Context.Libraries.Add("Net.Address", "Mono.Security");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS0246"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new AssemblyReferenceRepair(), new FrameworkLibraryRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(game.Files.ReadText("Assets/csc.rsp")).IsEqualTo("-r:Mono.Security.dll\n");
			await Assert.That(changes.Count).IsEqualTo(1).Because("the second error is about the same library");
			await Assert.That(game.GetDifferentMethods()).IsEmpty();
		}
	}

	[Test]
	public async Task AResponseFileWithAnythingElseIsLeftAlone()
	{
		using RepairFixture game = RepairFixture.Create(NetworkUser, extra: ("Mono.Security", NetworkSource));
		game.Context.Libraries.Add("Net", "Mono.Security");
		game.Files.WriteText("Assets/csc.rsp", "-r:System.Data.dll\n-analyzer:Evil.dll\n");

		using (Assert.Multiple())
		{
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "Mono.Security", true)).IsNull();
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "a.dll\" -analyzer:\"b", true)).IsNull();
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "a\n-analyzer:b", true)).IsNull();
			await Assert.That(game.Files.ReadText("Assets/csc.rsp")).Contains("-analyzer:Evil.dll");
		}
	}

	[Test]
	public async Task TheModuleOfAMovedTypeComesIntoTheManifest()
	{
		// The main library of the engine only says in which module the type is.
		using RepairFixture game = RepairFixture.Create("public class Door { public UnityEngine.Rigidbody Body; }",
			"[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(UnityEngine.Rigidbody))]",
			extra: ("UnityEngine.PhysicsModule", "namespace UnityEngine { public class Rigidbody { } }"));
		game.Files.WriteText("Packages/manifest.json", "{ \"dependencies\": { \"com.unity.ugui\": \"1.0.0\" } }");

		await Assert.That(game.GetErrorCodes()).IsEquivalentTo(["CS1069"]);
		IReadOnlyList<RepairChange> changes = game.Repair(new AssemblyReferenceRepair());

		using (Assert.Multiple())
		{
			await Assert.That(game.GetErrors()).IsEmpty();
			await Assert.That(changes.Count).IsEqualTo(1);
			await Assert.That(game.Files.ReadText("Packages/manifest.json").ReplaceLineEndings("\n")).IsEqualTo("{\n  \"dependencies\": {\n    \"com.unity.ugui\": \"1.0.0\",\n    \"com.unity.modules.physics\": \"1.0.0\"\n  }\n}");
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "UnityEngine.PhysicsModule", false)).IsNull().Because("it is there already");
			await Assert.That(ProjectReferences.Add(game.Context, "Assembly-CSharp", "UnityEngine.CoreModule", false)).IsNull().Because("there is no package for it, and Unity does not open a project with an unknown one");
		}
	}
}
