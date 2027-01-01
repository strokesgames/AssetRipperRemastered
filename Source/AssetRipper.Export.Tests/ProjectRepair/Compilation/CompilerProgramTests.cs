using AssetRipper.Export.Tests.ProjectRepair.Editors;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.Reflection;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Runs a real compiler in place of the one of an editor: the one of the .NET SDK that runs the tests.
/// </summary>
internal class CompilerProgramTests
{
	/// <summary>
	/// A game can have such names, and all of these characters mean something to the compiler or to a parser of its messages.
	/// </summary>
	private const string Script = "Assets/Scripts/Assembly-CSharp/Ga me/#1 -r [x](1,2)/D\u00fcr.cs";

	[Test]
	public async Task ErrorsOfTheCompilerComeBackWithTheirPlaces()
	{
		using FakeProject project = new();
		project.AddDefinition("Assets/Scripts/Library/Library.asmdef", "My.Library");
		project.Add("Assets/Scripts/Library/Key.cs", "public class Key { internal int secret; }");
		project.Add(Script, "public class D\u00fcr\n{\n\tprivate Key key;\n\tprivate int Open() => key.G\u00fcte;\n}\n");
		using FakeEditor editor = new("2022.3.62f3");
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		foreach (string library in (string[])["System.Runtime.dll", "System.Private.CoreLib.dll"])
		{
			editor.Add($"Editor/Data/NetStandard/ref/2.1.0/{library}");
			File.Copy(Path.Combine(runtime, library), Path.Combine(editor.DataFolder, "NetStandard", "ref", "2.1.0", library), true);
		}
		ScriptCompiler compiler = new(editor.Installation, project.Files, project.GameAssemblies, new CompilerProgram(FindSdk(editor.Installation)).Run);

		IReadOnlyDictionary<string, AssemblyCompilation> wrong = compiler.Compile(null, null);
		project.Files.WriteText(Script, "public class D\u00fcr\n{\n\tprivate Key key;\n\tprivate bool Open() => key != null;\n}\n");
		IReadOnlyDictionary<string, AssemblyCompilation> right = compiler.Compile(["Assembly-CSharp"], null);

		using (Assert.Multiple())
		{
			await Assert.That(wrong["My.Library"].Errors).IsEmpty();
			await Assert.That(AssemblyName.GetAssemblyName(wrong["My.Library"].Library!).Name).IsEqualTo("My.Library");
			await Assert.That(wrong["Assembly-CSharp"].Library).IsNull();
			await Assert.That(wrong["Assembly-CSharp"].StandIns).IsEmpty();
			CompilerMessage error = wrong["Assembly-CSharp"].Errors.Single();
			await Assert.That(error with { Text = "" }).IsEqualTo(new CompilerMessage(Script, 4, 28, "CS1061", ""));
			await Assert.That(error.Text).Contains("'Key' does not contain a definition for 'G\u00fcte'");
			await Assert.That(right["Assembly-CSharp"].Errors).IsEmpty();
			await Assert.That(File.Exists(right["Assembly-CSharp"].Library)).IsTrue();
		}
	}

	[Test]
	public async Task CompilerThatIsNotThereIsNamed()
	{
		using FakeProject project = new();
		using FakeEditor editor = new("2022.3.62f3");
		CompilerProgram program = new(new EditorLayout(editor.Installation, Path.Combine(editor.Folder, "csc"), null));

		await Assert.That(() => program.Run(Path.Combine(project.GameAssemblies, "arguments.rsp"), CancellationToken.None))
			.Throws<ScriptCompilerException>().WithMessageContaining("The C# compiler of Unity 2022.3.62f3 could not be started");
	}

	private static EditorLayout FindSdk(UnityEditorInstallation installation)
	{
		// The folder of the runtime is shared/Microsoft.NETCore.App/<version> inside the folder of the SDK.
		DirectoryInfo runtime = new(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
		string root = runtime.Parent!.Parent!.Parent!.FullName;
		string compiler = Directory.EnumerateFiles(Path.Combine(root, "sdk"), "csc.dll", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Last();
		return new EditorLayout(installation, compiler, Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
	}
}
