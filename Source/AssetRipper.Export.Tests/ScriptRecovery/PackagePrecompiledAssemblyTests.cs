using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using TUnit.Assertions.Enums;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// The precompiled assemblies a package scan records decide which game assemblies the package index attributes to a package,
/// so assemblies that no build can contain, and third-party libraries that projects replace with their own build, must be left out.
/// </summary>
internal class PackagePrecompiledAssemblyTests
{
	/// <summary>
	/// The plugin importer settings of an assembly that every platform loads.
	/// </summary>
	private const string AnyPlatformMeta = """
		fileFormatVersion: 2
		guid: 0123456789abcdef0123456789abcdef
		PluginImporter:
		  serializedVersion: 2
		  defineConstraints: []
		  isOverridable: 1
		  platformData:
		  - first:
		      : Any
		    second:
		      enabled: 0
		      settings:
		        Exclude Editor: 0
		        Exclude Win64: 0
		  - first:
		      Any:
		    second:
		      enabled: 1
		      settings: {}
		  - first:
		      Editor: Editor
		    second:
		      enabled: 1
		      settings:
		        DefaultValueInitialized: true
		""";

	/// <summary>
	/// The plugin importer settings of an editor-only assembly, as com.unity.nuget.mono-cecil writes them.
	/// </summary>
	private const string EditorOnlyMeta = """
		fileFormatVersion: 2
		guid: 9c645c01fff7ef4408fce23b5ffb344d
		PluginImporter:
		  serializedVersion: 2
		  isOverridable: 1
		  platformData:
		  - first:
		      '': Any
		    second:
		      enabled: 0
		      settings:
		        Exclude Editor: 0
		        Exclude Win64: 1
		  - first:
		      Any:
		    second:
		      enabled: 0
		      settings: {}
		  - first:
		      Editor: Editor
		    second:
		      enabled: 1
		      settings:
		        CPU: AnyCPU
		  - first:
		      Standalone: Win64
		    second:
		      enabled: 0
		      settings:
		        CPU: AnyCPU
		""";

	/// <summary>
	/// The plugin importer settings of an assembly that only one player platform loads.
	/// </summary>
	private const string StandaloneMeta = """
		fileFormatVersion: 2
		guid: fedcba9876543210fedcba9876543210
		PluginImporter:
		  platformData:
		  - first:
		      Any:
		    second:
		      enabled: 0
		      settings: {}
		  - first:
		      Editor: Editor
		    second:
		      enabled: 0
		      settings: {}
		  - first:
		      Standalone: Win64
		    second:
		      enabled: 1
		      settings:
		        CPU: x86_64
		""";

	/// <summary>
	/// The plugin importer settings of a Roslyn analyzer, which no platform loads.
	/// </summary>
	private const string AnalyzerMeta = """
		fileFormatVersion: 2
		guid: 00000000000000000000000000000abc
		labels:
		- RoslynAnalyzer
		PluginImporter:
		  platformData:
		  - first:
		      Any:
		    second:
		      enabled: 0
		      settings: {}
		  - first:
		      Editor: Editor
		    second:
		      enabled: 0
		      settings: {}
		""";

	/// <summary>
	/// The plugin importer settings of an assembly that only test runs define.
	/// </summary>
	private const string TestOnlyMeta = """
		fileFormatVersion: 2
		guid: 11111111111111111111111111111111
		PluginImporter:
		  defineConstraints:
		  - UNITY_INCLUDE_TESTS
		  isPreloaded: 0
		  platformData:
		  - first:
		      Any:
		    second:
		      enabled: 1
		      settings: {}
		""";

	/// <summary>
	/// The plugin importer settings of a third-party library that projects can leave out, as com.unity.services.wire writes them for websocket-sharp.
	/// </summary>
	private const string ProjectsCanLeaveItOutMeta = """
		fileFormatVersion: 2
		guid: 00d00d78d80b04938bef4374d15da12b
		PluginImporter:
		  defineConstraints:
		  - '!WIRE_EXCLUDE_WEBSOCKETSHARP'
		  isOverridable: 1
		  platformData:
		  - first:
		      Any:
		    second:
		      enabled: 1
		      settings: {}
		""";

	/// <summary>
	/// The plugin importer settings of an assembly that only editors before Unity 2021.1 load into players.
	/// </summary>
	private const string OlderEditorsMeta = """
		fileFormatVersion: 2
		guid: 22222222222222222222222222222222
		PluginImporter:
		  defineConstraints: ['!UNITY_2021_1_OR_NEWER']
		  platformData:
		  - first:
		      Any:
		    second:
		      enabled: 1
		      settings: {}
		""";

	private const string PackageJson = """{ "name": "com.example.widgets", "version": "1.2.3" }""";

	[Test]
	public async Task PrecompiledAssembliesThatNoBuildContainsAreLeftOut()
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"PackagePlugins_{Guid.NewGuid():N}");
		try
		{
			Write(root, "package.json", PackageJson);
			Write(root, "Runtime/Example.Widgets.asmdef", """{ "name": "Example.Widgets" }""");
			Write(root, "Plugins/Widgets.Runtime.dll", "");
			Write(root, "Plugins/Widgets.Runtime.dll.meta", AnyPlatformMeta);
			Write(root, "Plugins/Widgets.Standalone.dll", "");
			Write(root, "Plugins/Widgets.Standalone.dll.meta", StandaloneMeta);
			Write(root, "Plugins/Widgets.NoMeta.dll", "");
			Write(root, "Plugins/Widgets.TestOnly.dll", "");
			Write(root, "Plugins/Widgets.TestOnly.dll.meta", TestOnlyMeta);
			Write(root, "Mono.Cecil.dll", "");
			Write(root, "Mono.Cecil.dll.meta", EditorOnlyMeta);
			Write(root, "Analyzers/Widgets.Analyzer.dll", "");
			Write(root, "Analyzers/Widgets.Analyzer.dll.meta", AnalyzerMeta);
			Write(root, "Plugins/websocket-sharp.dll", "");
			Write(root, "Plugins/websocket-sharp.dll.meta", ProjectsCanLeaveItOutMeta);
			Write(root, "Plugins/Widgets.Legacy.dll", "");
			Write(root, "Plugins/Widgets.Legacy.dll.meta", OlderEditorsMeta);
			Write(root, "Plugins/Widgets.Json.dll", "");
			Write(root, "Plugins/Widgets.Json.dll.meta", OlderEditorsMeta.Replace("'!UNITY_2021_1_OR_NEWER'", "\"!WIDGETS_EXCLUDE_JSON\"", StringComparison.Ordinal));

			PackageScriptSet? set = PackageFolderScanner.Scan(root);

			await Assert.That(set).IsNotNull();
			await Assert.That(set!.PrecompiledAssemblies)
				.IsEquivalentTo(new[] { "Widgets.Legacy", "Widgets.NoMeta", "Widgets.Runtime", "Widgets.Standalone" }, CollectionOrdering.Matching)
				.Because("a negated Unity symbol only limits the editor versions, but a negated symbol of the project lets it bring its own build");
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}

	[Test]
	public async Task PrecompiledAssembliesNextToEditorOrTestAssembliesAreKept()
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"PackagePluginFolders_{Guid.NewGuid():N}");
		try
		{
			Write(root, "package.json", PackageJson);
			// Like com.unity.collections, which keeps System.IO.Hashing next to its test assembly. Players contain it, because the
			// define constraints of an assembly definition only apply to the scripts it compiles, not to the plugins in its folder.
			Write(root, "Tests/Example.Widgets.Tests.asmdef", """{ "name": "Example.Widgets.Tests", "defineConstraints": [ "UNITY_INCLUDE_TESTS" ] }""");
			Write(root, "Tests/System.IO.Hashing/System.IO.Hashing.dll", "");
			Write(root, "Tests/System.IO.Hashing/System.IO.Hashing.dll.meta", AnyPlatformMeta);
			Write(root, "Editor/Example.Widgets.Editor.asmdef", """{ "name": "Example.Widgets.Editor", "includePlatforms": [ "Editor" ] }""");
			Write(root, "Editor/Widgets.Native.dll", "");
			Write(root, "Editor/Widgets.Native.dll.meta", StandaloneMeta);
			Write(root, "Editor/Widgets.EditorTools.dll", "");
			Write(root, "Editor/Widgets.EditorTools.dll.meta", EditorOnlyMeta);

			PackageScriptSet? set = PackageFolderScanner.Scan(root);

			await Assert.That(set).IsNotNull();
			await Assert.That(set!.PrecompiledAssemblies).IsEquivalentTo(new[] { "System.IO.Hashing", "Widgets.Native" }, CollectionOrdering.Matching);
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}

	[Test]
	public async Task PackageArchivesReadPluginSettingsToo()
	{
		string root = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"PackagePluginArchive_{Guid.NewGuid():N}");
		try
		{
			Directory.CreateDirectory(root);
			string archive = Path.Combine(root, "com.example.widgets-1.2.3.tgz");
			using (FileStream stream = File.Create(archive))
			using (GZipStream compressed = new(stream, CompressionLevel.Fastest))
			using (TarWriter writer = new(compressed))
			{
				AddEntry(writer, "package/package.json", PackageJson);
				// Archives skip empty entries, so the assemblies get a header.
				AddEntry(writer, "package/Widgets.Runtime.dll", "MZ");
				AddEntry(writer, "package/Widgets.Runtime.dll.meta", AnyPlatformMeta);
				AddEntry(writer, "package/Mono.Cecil.dll", "MZ");
				AddEntry(writer, "package/Mono.Cecil.dll.meta", EditorOnlyMeta);
				AddEntry(writer, "package/Plugins/websocket-sharp.dll", "MZ");
				AddEntry(writer, "package/Plugins/websocket-sharp.dll.meta", ProjectsCanLeaveItOutMeta);
			}

			PackageScriptSet? set = PackageFolderScanner.Scan(archive);

			await Assert.That(set).IsNotNull();
			await Assert.That(set!.PrecompiledAssemblies).IsEquivalentTo(new[] { "Widgets.Runtime" }, CollectionOrdering.Matching);
		}
		finally
		{
			if (Directory.Exists(root))
			{
				Directory.Delete(root, true);
			}
		}
	}

	[Test]
	public async Task ScansCachedByAnOlderScannerAreNotUsed()
	{
		// Cache entries are only invalidated when their package files change, so the precompiled assemblies that an older
		// scanner recorded would otherwise stay in use.
		PackageScriptCacheFile older = new();
		// The version of caches written before the scanner read the plugin importer settings.
		older.FormatVersion = 3;
		PackageScriptCacheFile current = new();

		using (Assert.Multiple())
		{
			await Assert.That(older.IsCurrent).IsFalse();
			await Assert.That(current.IsCurrent).IsTrue();
		}
	}

	private static void Write(string root, string relativePath, string content)
	{
		string path = Path.Combine(root, relativePath);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
	}

	private static void AddEntry(TarWriter writer, string name, string content)
	{
		PaxTarEntry entry = new(TarEntryType.RegularFile, name);
		entry.DataStream = new MemoryStream(Encoding.UTF8.GetBytes(content));
		writer.WriteEntry(entry);
	}
}
