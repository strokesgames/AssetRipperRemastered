using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests what <see cref="UnityCompilation"/> finds in a project after Unity has opened it.
/// </summary>
internal class UnityCompilationTests
{
	[Test]
	public async Task LibrariesAreCompiledOnesOrThoseOfPackages()
	{
		using FakeProject project = new();
		project.Add("Library/ScriptAssemblies/Unity.Timeline.dll");
		project.Add("Library/PackageCache/com.unity.nuget.newtonsoft-json@3.2.1/Runtime/Newtonsoft.Json.dll");
		UnityCompilation compilation = new(project.Files.ProjectPath);

		using (Assert.Multiple())
		{
			await Assert.That(GetRelative(compilation.FindLibrary("Unity.Timeline"))).IsEqualTo("Library/ScriptAssemblies/Unity.Timeline.dll");
			await Assert.That(GetRelative(compilation.FindLibrary("Newtonsoft.Json"))).IsEqualTo("Library/PackageCache/com.unity.nuget.newtonsoft-json@3.2.1/Runtime/Newtonsoft.Json.dll");
			await Assert.That(compilation.FindLibrary("Other")).IsNull();
			await Assert.That(new UnityCompilation(project.GameAssemblies).FindLibrary("Other")).IsNull();
		}

		string? GetRelative(string? path)
		{
			return path is null ? null : project.Files.GetRelativePath(path);
		}
	}

	[Test]
	public async Task ReferencesComeFromTheBuildForTheEditor()
	{
		using FakeProject project = new();
		project.Add("Library/Bee/artifacts/1900b0aP.dag/Game.rsp", "-r:\"Player.dll\"\n");
		project.Add("Library/Bee/artifacts/1900b0aE.dag/Game.rsp", "-target:library\n-r:\"/Editor/Data/A.dll\"\n/reference:B.dll\n\"Assets/A.cs\"\n");
		project.Add("Library/MSBuild/obj/0a1b/StandaloneWindows64+Release/Seven.dll");
		project.Add("Library/MSBuild/obj/0a1b/StandaloneWindows64+Release/Unity.ReferencePaths.txt", "Player.dll\n");
		project.Add("Library/MSBuild/obj/0a1b/Release/Seven.dll");
		project.Add("Library/MSBuild/obj/0a1b/Release/Unity.ReferencePaths.txt", "C.dll\nD.dll\n");
		UnityCompilation compilation = new(project.Files.ProjectPath);

		using (Assert.Multiple())
		{
			await Assert.That(compilation.FindReferences("Game")).IsEquivalentTo(["/Editor/Data/A.dll", "B.dll"]);
			await Assert.That(compilation.FindReferences("Seven")).IsEquivalentTo(["C.dll", "D.dll"]).Because("Unity 7 has another list");
			await Assert.That(compilation.FindReferences("Other")).IsNull();
		}
	}
}
