using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

namespace AssetRipper.Export.Tests.ProjectRepair.Logic;

/// <summary>
/// Where the libraries of an editor are.
/// </summary>
internal class CompiledWorldTests
{
	/// <summary>
	/// The folders have other names since Unity 2021.2, and other ones on each system.
	/// </summary>
	[Test]
	[Arguments("unityjit-win32", "4.5")]
	[Arguments("unityjit-linux", "4.5")]
	[Arguments("unityjit-macos", "unityaot-macos")]
	[Arguments("unityjit", "4.7.1-api")]
	[Arguments("4.5", "4.5-api")]
	public async Task TheClassLibraryWithCodeIsFound(string expected, string other)
	{
		using DataFolder data = new();
		data.Create($"MonoBleedingEdge/lib/mono/{expected}/mscorlib.dll");
		data.Create($"MonoBleedingEdge/lib/mono/{expected}/Facades/netstandard.dll");
		data.Create($"MonoBleedingEdge/lib/mono/{other}/mscorlib.dll");
		IReadOnlyList<string> found = CompiledWorld.FindClassLibrary(data.Path);

		await Assert.That(found.Select(data.GetRelativePath)).IsEquivalentTo([$"MonoBleedingEdge/lib/mono/{expected}/mscorlib.dll", $"MonoBleedingEdge/lib/mono/{expected}/Facades/netstandard.dll"]);
	}

	[Test]
	public async Task AnEditorWithoutAClassLibraryIsNamed()
	{
		using DataFolder data = new();
		data.Create("MonoBleedingEdge/lib/mono/4.7.1-api/mscorlib.dll");

		await Assert.That(() => CompiledWorld.FindClassLibrary(data.Path)).Throws<DirectoryNotFoundException>();
	}

	[Test]
	public async Task TheLibrariesOfTheEditorItselfAreLeftOut()
	{
		using DataFolder data = new();
		data.Create("Managed/UnityEngine/UnityEngine.CoreModule.dll");
		data.Create("Managed/UnityEngine/UnityEditor.CoreModule.dll");

		await Assert.That(CompiledWorld.FindEngineLibraries(data.Path).Select(data.GetRelativePath)).IsEquivalentTo(["Managed/UnityEngine/UnityEngine.CoreModule.dll"]);
	}

	/// <summary>
	/// The folder with the data of an editor, with empty files.
	/// </summary>
	private sealed class DataFolder : IDisposable
	{
		public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "AssetRipperTests", $"{nameof(CompiledWorldTests)}_{Guid.NewGuid():N}");

		public DataFolder()
		{
			Directory.CreateDirectory(Path);
		}

		public void Create(string file)
		{
			string path = System.IO.Path.Combine(Path, file);
			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
			File.WriteAllBytes(path, []);
		}

		public string GetRelativePath(string file)
		{
			return System.IO.Path.GetRelativePath(Path, file).Replace('\\', '/');
		}

		public void Dispose()
		{
			Directory.Delete(Path, true);
		}
	}
}
