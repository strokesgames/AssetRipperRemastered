using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

internal class LibraryCheckTests
{
	private static readonly string Runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
	private static readonly string[] CoreLibraries = [Path.Combine(Runtime, "System.Runtime.dll"), Path.Combine(Runtime, "System.Private.CoreLib.dll")];

	[Test]
	public async Task GoodLibrariesAreAccepted()
	{
		using RepairFolder folder = new();
		ScriptProject project = await AddLibraries(folder, "Prices", "Fonts");

		LibraryCheck check = Create(folder, project, new TestProgram());

		using (Assert.Multiple())
		{
			await Assert.That(check.Check(null)).IsEmpty();
			await Assert.That(check.Notes).IsEmpty();
		}
	}

	[Test]
	public async Task ALibraryThatTheToolCannotReadIsNamed()
	{
		using RepairFolder folder = new();
		ScriptProject project = await AddLibraries(folder, "Prices", "Fonts");
		// The tool gets the file that it writes and then the library.
		TestProgram program = new TestProgram().Add(
			"if \"%~nx2\"==\"Fonts.dll\" (echo.& echo System.NullReferenceException: Object reference not set.& echo    at Main& exit 1)",
			"case \"$2\" in */Fonts.dll) echo; echo 'System.NullReferenceException: Object reference not set.'; echo '   at Main'; exit 1;; esac");

		IReadOnlyList<string> refusals = Create(folder, project, program).Check(null);

		await Assert.That(refusals).IsEquivalentTo(["Assets/Plugins/Fonts.dll cannot be read by the tool that Unity runs on every library: System.NullReferenceException: Object reference not set."]);
	}

	[Test]
	public async Task AToolThatDoesNotWorkSaysNothingAboutTheLibraries()
	{
		using RepairFolder folder = new();
		ScriptProject project = await AddLibraries(folder, "Prices", "Fonts");
		string engine = Path.Combine(folder.EditorPath, "Managed", "UnityEngine");
		Directory.CreateDirectory(engine);
		File.Copy(CoreLibraries[0], Path.Combine(engine, "UnityEngine.CoreModule.dll"));

		await Assert.That(Create(folder, project, new TestProgram().Add("exit 1", "exit 1")).Check(null)).IsEmpty();
	}

	[Test]
	public async Task ALibraryWithTheNameOfASourceAssemblyOrOfTheEngineIsANote()
	{
		using RepairFolder folder = new();
		ScriptProject project = await AddLibraries(folder, "Shop", "UnityEngine.AudioModule", "Prices");
		string engine = Path.Combine(folder.EditorPath, "Managed", "UnityEngine");
		Directory.CreateDirectory(engine);
		await File.WriteAllTextAsync(Path.Combine(engine, "UnityEngine.AudioModule.dll"), "");

		LibraryCheck check = Create(folder, project, null);

		using (Assert.Multiple())
		{
			await Assert.That(check.Check(null)).IsEmpty();
			await Assert.That(check.Notes).IsEquivalentTo(
			[
				"Assets/Plugins/Shop.dll has the name of an assembly with source, which can lead to problems that are hard to find.",
				"Assets/Plugins/UnityEngine.AudioModule.dll has the name of a library of the engine, which can lead to problems that are hard to find.",
			]);
		}
	}

	[Test]
	public async Task AMissingReferenceIsANote()
	{
		using RepairFolder folder = new();
		ScriptProject project = await AddLibraries(folder, "Prices", "Fonts");
		// Fonts uses Prices.
		LibraryCheck check = Create(folder, project with { Libraries = ["Assets/Plugins/Fonts.dll"] }, null);

		using (Assert.Multiple())
		{
			await Assert.That(check.Check(null)).IsEmpty();
			await Assert.That(check.Notes).IsEquivalentTo(["Assets/Plugins/Fonts.dll needs Prices, which the project does not have. Unity does not load it then."]);
		}
	}

	[Test]
	[Arguments("Tools/ScriptUpdater/ApiUpdater.MovedFromExtractor.exe", "Tools/netcorerun/netcorerun", true)]
	[Arguments("Tools/Compilation/ApiUpdater/ApiUpdater.MovedFromExtractor.dll", "Tools/netcorerun/netcorerun", true)]
	[Arguments("Tools/BuildPipeline/Compilation/ApiUpdater/ApiUpdater.MovedFromExtractor.dll", "netcorerun/netcorerun", true)]
	[Arguments("Tools/BuildPipeline/Compilation/ApiUpdater/ApiUpdater.MovedFromExtractor.dll", "DotNetSdk/dotnet", false)]
	[Arguments("Tools/ScriptUpdater/APIUpdater.ConfigurationValidator.exe", "Tools/netcorerun/netcorerun", false)]
	public async Task TheToolIsFoundWhereTheVersionsHaveIt(string tool, string host, bool found)
	{
		using RepairFolder folder = new();
		foreach (string path in (string[])[tool, OperatingSystem.IsWindows() ? $"{host}.exe" : host])
		{
			string file = Path.Combine(folder.EditorPath, path);
			Directory.CreateDirectory(Path.GetDirectoryName(file)!);
			await File.WriteAllTextAsync(file, "");
		}

		await Assert.That(MovedFromTool.Find(folder.EditorPath) is not null).IsEqualTo(found);
	}

	/// <summary>
	/// Compiles libraries, each of which uses the one before it.
	/// </summary>
	private static async Task<ScriptProject> AddLibraries(RepairFolder folder, params string[] names)
	{
		string plugins = Path.Combine(folder.Files.ProjectPath, "Assets", "Plugins");
		string build = Path.Combine(folder.EditorPath, "build");
		// The editor knows the class library.
		string classLibrary = Path.Combine(folder.EditorPath, "MonoBleedingEdge", "lib", "mono", "unityjit-win32");
		Directory.CreateDirectory(classLibrary);
		await File.WriteAllTextAsync(Path.Combine(classLibrary, "System.Runtime.dll"), "");
		await File.WriteAllTextAsync(Path.Combine(classLibrary, "System.Private.CoreLib.dll"), "");
		List<string> references = [.. CoreLibraries];
		string baseType = "object";
		for (int i = 0; i < names.Length; i++)
		{
			await Assert.That(await SourceCompiler.Compile($"public class Type{i} : {baseType} {{ }}", references, build, names[i])).IsEmpty();
			string path = Path.Combine(build, $"{names[i]}.dll");
			references.Add(path);
			File.Copy(path, Path.Combine(plugins, $"{names[i]}.dll"), true);
			baseType = $"Type{i}";
		}
		return RepairFolder.Project with { Libraries = [.. names.Select(name => $"Assets/Plugins/{name}.dll")] };
	}

	private static LibraryCheck Create(RepairFolder folder, ScriptProject project, TestProgram? program)
	{
		UnityEditorInstallation editor = new("2022.3.62f3", folder.EditorPath, "", folder.EditorPath);
		return new LibraryCheck(editor, folder.Files, project, program is null ? null : new MovedFromTool(program.Save(folder.EditorPath, "tool"), []));
	}
}
