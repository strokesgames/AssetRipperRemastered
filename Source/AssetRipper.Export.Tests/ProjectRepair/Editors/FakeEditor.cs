using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.Text;

namespace AssetRipper.Export.Tests.ProjectRepair.Editors;

/// <summary>
/// A folder with the files of Unity editors that matter for finding their compiler. All files are empty except for the lists that are read.
/// </summary>
internal sealed class FakeEditor : IDisposable
{
	private const string Data = "Editor/Data";

	/// <param name="name">The name of the folder of the installation.</param>
	public FakeEditor(string name)
	{
		Root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"FakeEditor_{Guid.NewGuid():N}");
		Folder = Path.Combine(Root, name);
		Directory.CreateDirectory(Folder);
	}

	/// <summary>
	/// The folder that has the installation.
	/// </summary>
	public string Root { get; }

	/// <summary>
	/// The folder of the installation.
	/// </summary>
	public string Folder { get; }

	/// <summary>
	/// The folder of the libraries, only for the layout of Windows and Linux.
	/// </summary>
	public string DataFolder => Path.Combine(Folder, "Editor", "Data");

	public UnityEditorInstallation Installation => new(Path.GetFileName(Folder), Folder, Path.Combine(Folder, "Editor", "Unity.exe"), DataFolder);

	/// <summary>
	/// Creates an editor with its compiler, its class libraries and a few modules, as the installed editors have them.
	/// </summary>
	public static FakeEditor Create(string version)
	{
		FakeEditor editor = new(version);
		editor.Add("Editor/Unity.exe");
		editor.AddVersionFile($"{Data}/Resources/unity default resources", version);
		int major = int.Parse(version.Split('.')[0]);
		switch (version)
		{
			case "2018.4.36f1" or "2020.3.48f1":
				editor.Add($"{Data}/Tools/Roslyn/csc.exe", $"{Data}/Tools/Roslyn/csc.dll");
				editor.AddFramework($"{Data}/MonoBleedingEdge/lib/mono/4.7.1-api");
				editor.AddStandard("2.0.0");
				if (major == 2018)
				{
					editor.Add($"{Data}/MonoBleedingEdge/lib/mono/unityscript/Boo.Lang.dll", $"{Data}/MonoBleedingEdge/lib/mono/unityscript/Boo.Lang.Parser.dll", $"{Data}/Managed/Unity.Locator.dll", $"{Data}/Managed/UnityEngine/UnityEngine.SpatialTrackingModule.dll", $"{Data}/UnityExtensions/Unity/TestRunner/UnityEngine.TestRunner.dll");
				}
				break;
			case "2021.3.58f1" or "2022.3.62f3" or "6000.3.30f1":
				editor.Add($"{Data}/DotNetSdkRoslyn/csc.dll", $"{Data}/NetCoreRuntime/dotnet.exe");
				editor.AddFramework($"{Data}/MonoBleedingEdge/lib/mono/4.7.1-api");
				editor.AddFramework($"{Data}/UnityReferenceAssemblies/unity-4.8-api");
				editor.AddStandard("2.1.0");
				break;
			case "6000.5.3f1":
				editor.Add($"{Data}/DotNetSdk/sdk/8.0.318/Roslyn/bincore/csc.dll", $"{Data}/NetCoreRuntime/dotnet.exe", $"{Data}/DotNetSdk/dotnet.exe");
				editor.AddFramework($"{Data}/UnityReferenceAssemblies/unity-4.8-api");
				editor.AddStandard("2.1.0");
				editor.AddTargetingPack("netstandard2.1");
				editor.AddTargetingPack("net8.0");
				editor.Add($"{Data}/DotNetSdk/packs/Microsoft.NETCore.App.Ref/8.0.24/ref/net8.0/System.Runtime.dll");
				break;
			case "7000.0.0a23":
				editor.Add($"{Data}/DotNetSdk/sdk/10.0.303/Roslyn/bincore/csc.dll", $"{Data}/DotNetSdk/dotnet.exe");
				editor.AddFramework($"{Data}/UnityReferenceAssemblies/unity-4.8-api");
				editor.AddStandard("2.1.0");
				editor.AddTargetingPack("netstandard2.1");
				editor.AddTargetingPack("net10.0");
				editor.Add($"{Data}/DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.11/ref/net10.0/System.Runtime.dll", $"{Data}/DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.11/ref/net10.0/System.Runtime.xml");
				editor.AddAnalyzerPack($"{Data}/DotNetSdk/packs/Microsoft.NETCore.App.Ref/10.0.11", "analyzers/dotnet/cs/System.Text.RegularExpressions.Generator.dll");
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(version));
		}
		if (version is "2022.3.62f3")
		{
			editor.Add($"{Data}/Tools/Unity.SourceGenerators/Unity.SourceGenerators.dll", $"{Data}/Tools/Unity.SourceGenerators/Unity.SourceGenerators.pdb");
		}
		else if (major >= 6000)
		{
			editor.Add($"{Data}/Tools/BuildPipeline/Unity.SourceGenerators/Unity.SourceGenerators.dll", $"{Data}/Tools/BuildPipeline/Bee.Core.dll");
		}
		editor.AddEngine(version, major);
		return editor;
	}

	public void Add(params ReadOnlySpan<string> paths)
	{
		foreach (string path in paths)
		{
			AddText(path, "");
		}
	}

	public void AddText(string path, string text)
	{
		string file = Path.Combine(Folder, path);
		Directory.CreateDirectory(Path.GetDirectoryName(file)!);
		File.WriteAllText(file, text);
	}

	/// <summary>
	/// The real file starts with a binary header that has the version in it.
	/// </summary>
	public void AddVersionFile(string path, string version)
	{
		AddText(path, $"\0\0\0\0\0\0\0\u0016\0\0\0\0\0\0\0\0\0\0\u0001\u0002{version}\0\u0013{new string('\0', 200)}9.9.9f9");
	}

	/// <summary>
	/// Turns paths into those relative to the installation.
	/// </summary>
	public string[] ToRelative(IEnumerable<string> paths)
	{
		return [.. paths.Select(path => Path.GetRelativePath(DataFolder, path).Replace('\\', '/'))];
	}

	public void Dispose()
	{
		Directory.Delete(Root, true);
	}

	private void AddEngine(string version, int major)
	{
		Add($"{Data}/Managed/UnityEngine/UnityEngine.dll", $"{Data}/Managed/UnityEngine/UnityEngine.xml", $"{Data}/Managed/UnityEngine/UnityEngine.CoreModule.dll",
			$"{Data}/Managed/UnityEngine/UnityEngine.PhysicsModule.dll", $"{Data}/Managed/UnityEngine/UnityEngine.VehiclesModule.dll", $"{Data}/Managed/UnityEngine/UnityEngine.WindModule.dll",
			$"{Data}/Managed/UnityEditor.dll", $"{Data}/Managed/UnityEditor.Graphs.dll", $"{Data}/Managed/Unity.Cecil.dll");
		AddPackage("com.unity.modules.physics", "");
		AddPackage("com.unity.modules.vehicles", "\"com.unity.modules.physics\": \"1.0.0\"");
		AddPackage("com.unity.modules.wind", "");
		AddPackage("com.unity.ugui", "\"com.unity.modules.ui\": \"1.0.0\"");
		if (major >= 2020)
		{
			Add($"{Data}/Managed/UnityEngine/UnityEditor.dll", $"{Data}/Managed/UnityEngine/UnityEditor.CoreModule.dll", $"{Data}/Managed/UnityEngine/Unity.Cecil.dll");
		}
		else
		{
			Add($"{Data}/UnityExtensions/Unity/GUISystem/UnityEngine.UI.dll", $"{Data}/UnityExtensions/Unity/GUISystem/Editor/UnityEditor.UI.dll", $"{Data}/UnityExtensions/Unity/GUISystem/Standalone/UnityEngine.UI.dll",
				$"{Data}/UnityExtensions/Unity/Timeline/Runtime/UnityEngine.Timeline.dll", $"{Data}/UnityExtensions/Unity/Timeline/RuntimeEditor/UnityEngine.Timeline.dll", $"{Data}/UnityExtensions/Unity/UnityVR/Editor/UnityEditor.VR.dll");
		}
		if (version is "6000.5.3f1" or "7000.0.0a23")
		{
			Add($"{Data}/Managed/UnityEngine/Unity.Scripting.dll", $"{Data}/Managed/UnityEngine/Newtonsoft.Json.dll", $"{Data}/Managed/UnityEngine/UnityEditor.MSBuild.dll",
				$"{Data}/Tools/BuildPipeline/Unity.Analyzers.Common/Unity.Analyzers.Common.dll");
		}
		if (major >= 7000)
		{
			Add($"{Data}/Managed/Bootstrap/Unity.Scripting.dll", $"{Data}/Managed/Bootstrap/Unity.Private.Scripting.dll");
		}
	}

	private void AddPackage(string name, string dependencies)
	{
		AddText($"{Data}/Resources/PackageManager/BuiltInPackages/{name}/package.json", $$"""{ "name": "{{name}}", "version": "1.0.0", "dependencies": { {{dependencies}} } }""");
	}

	/// <summary>
	/// Three libraries that scripts always get, two that they get since some version, one that no script gets by itself, and two facades.
	/// </summary>
	private void AddFramework(string folder)
	{
		Add($"{folder}/mscorlib.dll", $"{folder}/mscorlib.xml", $"{folder}/System.dll", $"{folder}/System.Core.dll", $"{folder}/System.IO.Compression.dll", $"{folder}/System.Drawing.dll", $"{folder}/Mono.Security.dll", $"{folder}/Facades/netstandard.dll", $"{folder}/Facades/System.Runtime.dll");
	}

	private void AddStandard(string version)
	{
		Add($"{Data}/NetStandard/ref/{version}/netstandard.dll", $"{Data}/NetStandard/compat/{version}/shims/netfx/mscorlib.dll",
			$"{Data}/NetStandard/compat/{version}/shims/netstandard/System.IO.dll", $"{Data}/NetStandard/Extensions/2.0.0/System.Numerics.Vectors.dll",
			$"{Data}/NetStandard/EditorExtensions/System.CodeDom.dll");
	}

	private void AddTargetingPack(string framework)
	{
		string folder = $"{Data}/BCLExtensions/TargetingPacks/{framework}";
		Add($"{folder}/ref/System.IO.Hashing.dll", $"{folder}/ref/System.IO.Hashing.xml");
		AddAnalyzerPack(folder, "analyzers/dotnet/roslyn4.0/cs/System.Text.Json.SourceGeneration.dll");
	}

	private void AddAnalyzerPack(string folder, string analyzer)
	{
		Add($"{folder}/{analyzer}", $"{folder}/analyzers/dotnet/roslyn3.11/cs/System.Text.Json.SourceGeneration.dll");
		StringBuilder list = new();
		list.Append("<FileList Name=\"Test\">\n");
		list.Append("  <File Path=\"ref/System.IO.Hashing.dll\" Type=\"Managed\" />\n");
		list.Append($"  <File Path=\"{analyzer}\" Type=\"Analyzer\" Language=\"cs\" />\n");
		list.Append("</FileList>\n");
		AddText($"{folder}/data/FrameworkList.xml", list.ToString());
	}
}
