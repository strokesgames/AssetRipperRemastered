using AssetRipper.Import.Logging;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// The libraries of a Unity editor that it gives to the C# compiler for the scripts of a project.
/// </summary>
/// <remarks>
/// The lists are the same as those of the editor, and this matters: with one library too many, scripts have errors that they do not have
/// in Unity. Only the libraries of the installed platforms are missing (<c>PlaybackEngines</c>), which code of a game cannot use.
/// </remarks>
internal sealed partial class EditorReferences
{
	/// <summary>
	/// The first version whose scripts use the class library of .NET itself.
	/// </summary>
	public const int FirstVersionWithNet = 7000;
	private const string ModulePackagePrefix = "com.unity.modules.";
	private const string TargetingPacks = "BCLExtensions/TargetingPacks";
	private const string StandardTargetingPack = "netstandard2.1";

	/// <summary>
	/// The libraries of the engine that the editor has but does not give to scripts. In Unity 2018, the types of the second one are in an
	/// extension as well.
	/// </summary>
	private static readonly string[] HiddenLibraries = ["UnityEditor.MSBuild", "UnityEngine.SpatialTrackingModule"];

	private static readonly string[] UnityScriptLibraries = ["Boo.Lang.dll", "UnityScript.Lang.dll", "UnityScript.dll"];

	/// <summary>
	/// The libraries of the .NET Framework that every script gets. The editor has many more.
	/// </summary>
	private static readonly string[] FrameworkLibraries =
	[
		"Microsoft.CSharp.dll", "System.Core.dll", "System.Data.dll", "System.Net.Http.dll", "System.Numerics.Vectors.dll", "System.Numerics.dll",
		"System.Runtime.Serialization.dll", "System.Xml.Linq.dll", "System.Xml.dll", "System.dll", "mscorlib.dll",
	];

	/// <summary>
	/// The libraries that came later, each with the first version that is known to have it. An older version could have it too. If it does,
	/// a <c>csc.rsp</c> that asks for it does no harm there, but a script that has nothing would not compile.
	/// </summary>
	private static readonly (UnityVersion First, string Library)[] NewerFrameworkLibraries =
	[
		(new UnityVersion(2020, 3), "System.IO.Compression.dll"),
		(new UnityVersion(2021, 2), "System.ComponentModel.Composition.dll"),
		(new UnityVersion(2021, 2), "System.Data.DataSetExtensions.dll"),
		(new UnityVersion(2021, 2), "System.Drawing.dll"),
		(new UnityVersion(2021, 2), "System.IO.Compression.FileSystem.dll"),
		(new UnityVersion(2021, 2), "System.Transactions.dll"),
	];

	private readonly string data;
	private readonly UnityVersion version;
	private readonly Lazy<Dictionary<string, string[]>> modulePackages;

	public EditorReferences(UnityEditorInstallation editor)
	{
		data = editor.DataFolder;
		version = UnityVersion.TryParse(editor.Version, out UnityVersion parsed, out _) ? parsed : default;
		modulePackages = new(FindModulePackages);
	}

	private bool UsesNet => version.Major >= FirstVersionWithNet;

	/// <summary>
	/// Finds the class library.
	/// </summary>
	/// <param name="usesNetFramework">Whether the project uses the .NET Framework instead of .NET Standard. Since Unity 7 there is only one class library.</param>
	/// <returns>The paths, sorted.</returns>
	public IReadOnlyList<string> FindFramework(bool usesNetFramework)
	{
		if (UsesNet)
		{
			string pack = FindNetReferences();
			return Sort([.. FindLibraries(pack), .. FindTargetingPack(Path.GetFileName(pack))]);
		}
		if (usesNetFramework)
		{
			string folder = GetFrameworkFolder();
			return Sort(
			[
				.. FrameworkLibraries.Concat(NewerFrameworkLibraries.Where(library => version >= library.First).Select(library => library.Library))
					.Select(library => Path.Join(folder, library)).Where(File.Exists),
				.. FindLibraries(Path.Join(folder, "Facades")),
				// Unity 2018 could still open projects with UnityScript.
				.. UnityScriptLibraries.Select(library => Path.Join(data, "MonoBleedingEdge", "lib", "mono", "unityscript", library)).Where(File.Exists),
				.. FindTargetingPack(StandardTargetingPack),
			]);
		}
		string standard = Path.Join(data, "NetStandard");
		return Sort(
		[
			.. FindLibrariesBelow(Path.Join(standard, "ref")),
			.. FindLibrariesBelow(Path.Join(standard, "compat")),
			.. FindLibrariesBelow(Path.Join(standard, "Extensions")),
			.. FindTargetingPack(StandardTargetingPack),
		]);
	}

	/// <summary>
	/// Finds a library of the .NET Framework that scripts only get if a <c>csc.rsp</c> asks for it, such as <c>Mono.Security.dll</c>.
	/// </summary>
	/// <param name="fileName">The name of the file.</param>
	public string? FindFrameworkLibrary(string fileName)
	{
		if (UsesNet || Path.GetFileName(fileName) != fileName)
		{
			return null;
		}
		string path = Path.Join(GetFrameworkFolder(), fileName);
		return File.Exists(path) ? path : null;
	}

	/// <summary>
	/// Finds the libraries of the engine and of the editor.
	/// </summary>
	/// <param name="modules">
	/// The built-in packages of the project with everything they need, see <see cref="FindModules"/>. Null means all, which scripts for the
	/// editor get.
	/// </param>
	/// <param name="isGameAssembly">
	/// Whether this is for <c>Assembly-CSharp</c> or <c>Assembly-CSharp-firstpass</c>. They get a little less than assemblies with a definition,
	/// which could also be made for the editor.
	/// </param>
	/// <returns>The paths, sorted.</returns>
	public IReadOnlyList<string> FindEngine(IReadOnlySet<string>? modules, bool isGameAssembly)
	{
		string managed = Path.Join(data, "Managed");
		string engine = Path.Join(managed, "UnityEngine");
		List<string> result = [.. FindLibraries(engine).Where(file => IsForScripts(Path.GetFileNameWithoutExtension(file), modules))];

		string scripting = Path.Join(managed, "Bootstrap", "Unity.Scripting.dll");
		AddIfExists(result, File.Exists(scripting) ? scripting : Path.Join(engine, "Unity.Scripting.dll"));
		if (UsesNet || !isGameAssembly)
		{
			AddIfExists(result, Path.Join(managed, "UnityEditor.Graphs.dll"));
		}
		if (!File.Exists(Path.Join(engine, "UnityEditor.dll")))
		{
			// The editor was one library before it was split into modules.
			AddIfExists(result, Path.Join(managed, "UnityEditor.dll"));
			AddIfExists(result, Path.Join(managed, "Unity.Locator.dll"));
		}
		result.AddRange(FindExtensions());
		return Sort(result);
	}

	/// <summary>
	/// Finds all libraries of the class library and of the engine.
	/// </summary>
	/// <returns>The paths, and which of these libraries scripts only see if a <c>csc.rsp</c> or the manifest asks for them.</returns>
	public IEnumerable<(string Path, bool IsHidden)> FindAll()
	{
		HashSet<string> visible = [.. FindFramework(true), .. FindEngine(new HashSet<string>(), false)];
		return Sort([.. FindLibraries(UsesNet ? FindNetReferences() : GetFrameworkFolder()), .. FindEngine(null, false)])
			.Select(path => (path, !visible.Contains(path)));
	}

	/// <summary>
	/// The packages of a manifest that are modules of the engine, with all modules that they need.
	/// </summary>
	/// <param name="packages">The names of all packages in the manifest.</param>
	public IReadOnlySet<string> FindModules(IEnumerable<string> packages)
	{
		HashSet<string> result = new(StringComparer.Ordinal);
		Stack<string> open = new(packages);
		HashSet<string> seen = new(StringComparer.Ordinal);
		while (open.TryPop(out string? package))
		{
			if (!seen.Add(package))
			{
				continue;
			}
			if (package.StartsWith(ModulePackagePrefix, StringComparison.Ordinal))
			{
				result.Add(package);
			}
			foreach (string dependency in modulePackages.Value.GetValueOrDefault(package, []))
			{
				open.Push(dependency);
			}
		}
		return result;
	}

	/// <summary>
	/// Finds the source generators and analyzers that the editor hands to the compiler. All of them belong to the editor and not to the project.
	/// </summary>
	public IReadOnlyList<string> FindAnalyzers()
	{
		string pipeline = Path.Join(data, "Tools", "BuildPipeline");
		List<string> result =
		[
			.. FindLibraries(Path.Join(data, "Tools", "Unity.SourceGenerators")),
			.. FindLibraries(Path.Join(pipeline, "Unity.SourceGenerators")),
		];
		if (Directory.Exists(pipeline))
		{
			result.AddRange(Directory.EnumerateDirectories(pipeline, "Unity.Analyzers*").SelectMany(FindLibraries));
		}
		string framework = StandardTargetingPack;
		if (UsesNet)
		{
			string references = FindNetReferences();
			framework = Path.GetFileName(references);
			result.AddRange(FindTargetingPackAnalyzers(Path.GetFullPath(Path.Join(references, "..", ".."))));
		}
		result.AddRange(FindTargetingPackAnalyzers(Path.Join(data, TargetingPacks, framework)));
		return Sort(result);
	}

	private bool IsForScripts(string name, IReadOnlySet<string>? modules)
	{
		if (!name.Equals("UnityEngine", StringComparison.Ordinal)
			&& !name.Equals("UnityEditor", StringComparison.Ordinal)
			&& !name.StartsWith("UnityEngine.", StringComparison.Ordinal)
			&& !name.StartsWith("UnityEditor.", StringComparison.Ordinal))
		{
			return false;
		}
		if (HiddenLibraries.Contains(name, StringComparer.Ordinal))
		{
			return false;
		}
		Match module = ModuleName.Match(name);
		if (modules is null || !module.Success)
		{
			return true;
		}
		string package = $"{ModulePackagePrefix}{module.Groups[1].Value.ToLowerInvariant()}";
		return modules.Contains(package) || !modulePackages.Value.ContainsKey(package);
	}

	/// <summary>
	/// Before there were packages, parts of the engine such as <c>UnityEngine.UI</c> were extensions of the editor.
	/// </summary>
	/// <remarks>
	/// The parts of the extensions for the editor and for tests are left out. Unity gives the first ones to assemblies with a definition, but
	/// no code of a game can use them.
	/// </remarks>
	private IEnumerable<string> FindExtensions()
	{
		string folder = Path.Join(data, "UnityExtensions", "Unity");
		if (!Directory.Exists(folder))
		{
			return [];
		}
		return Directory.EnumerateDirectories(folder).Where(extension => Path.GetFileName(extension) != "TestRunner").SelectMany(extension =>
		{
			string runtime = Path.Join(extension, "RuntimeEditor");
			return FindLibraries(Directory.Exists(runtime) ? runtime : extension);
		});
	}

	/// <summary>
	/// The built-in packages of the editor and the packages that they need.
	/// </summary>
	private Dictionary<string, string[]> FindModulePackages()
	{
		Dictionary<string, string[]> result = new(StringComparer.Ordinal);
		string folder = Path.Join(data, "Resources", "PackageManager", "BuiltInPackages");
		if (!Directory.Exists(folder))
		{
			return result;
		}
		foreach (string package in Directory.EnumerateDirectories(folder))
		{
			string file = Path.Join(package, "package.json");
			if (File.Exists(file))
			{
				result.Add(Path.GetFileName(package), ReadDependencies(file));
			}
		}
		return result;
	}

	private static string[] ReadDependencies(string file)
	{
		try
		{
			using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file));
			return document.RootElement.TryGetProperty("dependencies", out JsonElement dependencies) && dependencies.ValueKind is JsonValueKind.Object
				? [.. dependencies.EnumerateObject().Select(dependency => dependency.Name)]
				: [];
		}
		catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
		{
			Logger.Warning(LogCategory.Export, $"The dependencies of the built-in package {Path.GetFileName(Path.GetDirectoryName(file))} could not be read: {exception.Message}");
			return [];
		}
	}

	private string GetFrameworkFolder()
	{
		string current = Path.Join(data, "UnityReferenceAssemblies", "unity-4.8-api");
		return Directory.Exists(current) ? current : Path.Join(data, "MonoBleedingEdge", "lib", "mono", "4.7.1-api");
	}

	/// <summary>
	/// The folder with the class library of .NET, whose name is the target framework, such as <c>net10.0</c>.
	/// </summary>
	private string FindNetReferences()
	{
		string packs = Path.Join(data, "DotNetSdk", "packs", "Microsoft.NETCore.App.Ref");
		return NumberedFolders.FindNewestFirst(packs)
			.Select(pack => Path.Join(pack, "ref"))
			.Where(Directory.Exists)
			.SelectMany(folder => Directory.EnumerateDirectories(folder, "net*"))
			.FirstOrDefault() ?? throw new DirectoryNotFoundException("The Unity editor has no class library for the compiler.");
	}

	private IEnumerable<string> FindTargetingPack(string framework)
	{
		return FindLibraries(Path.Join(data, TargetingPacks, framework, "ref"));
	}

	/// <summary>
	/// A list in the pack says which of its analyzers count.
	/// </summary>
	private static IEnumerable<string> FindTargetingPackAnalyzers(string pack)
	{
		string list = Path.Join(pack, "data", "FrameworkList.xml");
		if (!File.Exists(list))
		{
			return [];
		}
		try
		{
			return
			[
				.. XDocument.Load(list).Descendants("File")
					.Where(file => file.Attribute("Type")?.Value == "Analyzer")
					.Select(file => file.Attribute("Path")?.Value)
					.OfType<string>()
					.Select(path => Path.Join(pack, path))
					.Where(File.Exists),
			];
		}
		catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
		{
			Logger.Warning(LogCategory.Export, $"The analyzers of the Unity editor could not be read: {exception.Message}");
			return [];
		}
	}

	private static IEnumerable<string> FindLibraries(string folder)
	{
		return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.dll") : [];
	}

	private static IEnumerable<string> FindLibrariesBelow(string folder)
	{
		return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories) : [];
	}

	private static void AddIfExists(List<string> files, string file)
	{
		if (File.Exists(file))
		{
			files.Add(file);
		}
	}

	private static string[] Sort(IEnumerable<string> files)
	{
		return [.. files.Select(Path.GetFullPath).Order(StringComparer.Ordinal)];
	}

	[GeneratedRegex(@"^UnityEngine\.(\w+)Module$")]
	private static partial Regex ModuleName { get; }
}
