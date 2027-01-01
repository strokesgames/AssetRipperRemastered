using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.Tests.ProjectRepair.Editors;

/// <summary>
/// Tests that <see cref="EditorLayout"/> finds the compiler of every kind of editor.
/// </summary>
internal class EditorLayoutTests
{
	[Test]
	[Arguments("2018.4.36f1", "Tools/Roslyn/csc.exe", null)]
	[Arguments("2020.3.48f1", "Tools/Roslyn/csc.exe", null)]
	[Arguments("2021.3.58f1", "DotNetSdkRoslyn/csc.dll", "NetCoreRuntime/dotnet.exe")]
	[Arguments("2022.3.62f3", "DotNetSdkRoslyn/csc.dll", "NetCoreRuntime/dotnet.exe")]
	[Arguments("6000.3.30f1", "DotNetSdkRoslyn/csc.dll", "NetCoreRuntime/dotnet.exe")]
	[Arguments("6000.5.3f1", "DotNetSdk/sdk/8.0.318/Roslyn/bincore/csc.dll", "NetCoreRuntime/dotnet.exe")]
	[Arguments("7000.0.0a23", "DotNetSdk/sdk/10.0.303/Roslyn/bincore/csc.dll", "DotNetSdk/dotnet.exe")]
	public async Task CompilerIsFoundInEveryVersion(string version, string compiler, string? runtime)
	{
		using FakeEditor editor = FakeEditor.Create(version);

		EditorLayout? layout = EditorLayout.Open(editor.Folder);

		await Assert.That(layout).IsNotNull();
		using (Assert.Multiple())
		{
			await Assert.That(editor.ToRelative([layout!.Compiler]).Single()).IsEqualTo(compiler);
			await Assert.That(layout.Runtime is null ? null : editor.ToRelative([layout.Runtime]).Single()).IsEqualTo(runtime);
			await Assert.That(layout.Installation).IsEqualTo(editor.Installation);
		}
	}

	[Test]
	[Arguments("")]
	[Arguments("/")]
	[Arguments("/Editor")]
	[Arguments("/Editor/")]
	[Arguments("/Editor/Data")]
	[Arguments("/Editor/Unity.exe")]
	public async Task EveryPathOfTheEditorIsUnderstood(string part)
	{
		using FakeEditor editor = FakeEditor.Create("2022.3.62f3");

		await Assert.That(EditorLayout.Open(editor.Folder + part)?.Installation).IsEqualTo(editor.Installation);
	}

	[Test]
	public async Task VersionOfARenamedFolderComesFromTheEditor()
	{
		using FakeEditor editor = new("Unity");
		editor.Add("Editor/Unity.exe", "Editor/Data/Tools/Roslyn/csc.exe", "Editor/Data/Managed/UnityEngine/UnityEngine.dll");

		EditorLayout? unknown = EditorLayout.Open(editor.Folder);
		editor.AddVersionFile("Editor/Data/Resources/unity default resources", "2019.4.9f1");
		editor.AddVersionFile("Editor/Data/Resources/unity editor resources", "2019.4.26f1c1");
		editor.AddVersionFile("Editor/Data/Resources/unity_builtin_extra", "2019.4.18f1");
		EditorLayout? known = EditorLayout.Open(editor.Folder);

		using (Assert.Multiple())
		{
			await Assert.That(unknown).IsNull().Because("nothing says which version it is");
			await Assert.That(known?.Installation.Version).IsEqualTo("2019.4.26f1c1").Because("an editor keeps old files that did not change");
		}
	}

	[Test]
	public async Task VersionInTheNameOfTheFolderIsExact()
	{
		using FakeEditor editor = new("2021.3.21f1-x86_64");
		editor.Add("Editor/Unity.exe", "Editor/Data/Tools/Roslyn/csc.exe", "Editor/Data/Managed/UnityEngine/UnityEngine.dll");
		editor.AddVersionFile("Editor/Data/Resources/unity editor resources", "2021.3.18f1");

		await Assert.That(EditorLayout.Open(editor.Folder)?.Installation.Version).IsEqualTo("2021.3.21f1");
	}

	[Test]
	public async Task VersionOnMacComesFromTheBundle()
	{
		using FakeEditor editor = new("Unity");
		editor.Add("Unity.app/Contents/MacOS/Unity", "Unity.app/Contents/Tools/Roslyn/csc", "Unity.app/Contents/Managed/UnityEngine/UnityEngine.dll");
		editor.AddText("Unity.app/Contents/Info.plist", "<plist><dict>\n\t<key>CFBundleShortVersionString</key>\n\t<string>Unity version 1.2.3f4</string>\n\t<key>CFBundleVersion</key>\n\t<string>2020.3.48f1</string>\n</dict></plist>");

		await Assert.That(EditorLayout.Open(editor.Folder)?.Installation.Version).IsEqualTo("2020.3.48f1");
	}

	[Test]
	public async Task NewestCompilerOfTheSdkIsUsed()
	{
		using FakeEditor editor = FakeEditor.Create("7000.0.0a23");
		editor.Add("Editor/Data/DotNetSdk/sdk/9.0.900/Roslyn/bincore/csc.dll", "Editor/Data/DotNetSdk/sdk/10.0.1000/Roslyn/bincore/csc.dll", "Editor/Data/DotNetSdk/sdk/11.0.100/Roslyn/other.dll");

		await Assert.That(editor.ToRelative([EditorLayout.Open(editor.Folder)!.Compiler]).Single()).IsEqualTo("DotNetSdk/sdk/10.0.1000/Roslyn/bincore/csc.dll");
	}

	[Test]
	[Arguments("Editor/Unity.exe")]
	[Arguments("Editor/Data/DotNetSdkRoslyn/csc.dll")]
	[Arguments("Editor/Data/NetCoreRuntime/dotnet.exe")]
	public async Task FolderWithoutAPartOfTheEditorIsNone(string missing)
	{
		using FakeEditor editor = FakeEditor.Create("2022.3.62f3");
		File.Delete(Path.Combine(editor.Folder, missing));

		await Assert.That(EditorLayout.Open(editor.Folder)).IsNull();
	}

	/// <remarks>
	/// Nobody has looked at such an installation. The folders come from what is known about them.
	/// </remarks>
	[Test]
	[Arguments("Unity.app/Contents", "DotNetSdkRoslyn/csc.dll", "NetCoreRuntime/dotnet")]
	[Arguments("Unity.app/Contents", "Tools/Roslyn/csc", null)]
	[Arguments("Unity.app/Contents/Resources/Scripting", "DotNetSdkRoslyn/csc.dll", "NetCoreRuntime/dotnet")]
	public async Task EditorForMacIsUnderstood(string data, string compiler, string? runtime)
	{
		using FakeEditor editor = new("6000.3.30f1");
		editor.Add("Unity.app/Contents/MacOS/Unity", $"{data}/{compiler}", $"{data}/Managed/UnityEngine/UnityEngine.dll");
		if (runtime is not null)
		{
			editor.Add($"{data}/{runtime}");
		}

		foreach (string part in (string[])["", "/Unity.app", "/Unity.app/Contents", "/Unity.app/Contents/MacOS/Unity"])
		{
			EditorLayout? layout = EditorLayout.Open(editor.Folder + part);

			using (Assert.Multiple())
			{
				await Assert.That(layout?.Installation).IsEqualTo(new UnityEditorInstallation("6000.3.30f1", editor.Folder, GetPath("Unity.app/Contents/MacOS/Unity"), GetPath(data)));
				await Assert.That(layout?.Compiler).IsEqualTo(GetPath($"{data}/{compiler}"));
				await Assert.That(layout?.Runtime).IsEqualTo(runtime is null ? null : GetPath($"{data}/{runtime}"));
			}
		}

		string GetPath(string path)
		{
			return Path.GetFullPath(Path.Combine(editor.Folder, path));
		}
	}

	[Test]
	public async Task EditorForLinuxIsUnderstood()
	{
		using FakeEditor editor = new("2022.3.62f3");
		editor.Add("Editor/Unity", "Editor/Data/DotNetSdkRoslyn/csc.dll", "Editor/Data/NetCoreRuntime/dotnet", "Editor/Data/Managed/UnityEngine/UnityEngine.dll");

		EditorLayout? layout = EditorLayout.Open(Path.Combine(editor.Folder, "Editor", "Unity"));

		using (Assert.Multiple())
		{
			await Assert.That(layout?.Installation).IsEqualTo(editor.Installation with { Program = Path.Combine(editor.Folder, "Editor", "Unity") });
			await Assert.That(editor.ToRelative([layout!.Runtime!]).Single()).IsEqualTo("NetCoreRuntime/dotnet");
		}
	}
}
