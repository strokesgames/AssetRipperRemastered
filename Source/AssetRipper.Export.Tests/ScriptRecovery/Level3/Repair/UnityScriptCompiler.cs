using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Compiles scripts with the compiler and the libraries of a Unity editor, without starting the editor.
/// </summary>
/// <remarks>
/// The arguments are those of the editor: the engine modules, 17 libraries of the framework with their facades, all libraries of the
/// project, and the assemblies that an assembly definition names, but not the ones behind them.
/// </remarks>
internal sealed partial class UnityScriptCompiler
{
	/// <summary>
	/// A method with <c>[Conditional]</c> is only called if its symbol is defined, so the symbols of the editor matter without any
	/// <c>#if</c> in the scripts.
	/// </summary>
	private const string Symbols = "DEBUG;TRACE;UNITY_ASSERTIONS;UNITY_EDITOR;UNITY_EDITOR_64;UNITY_EDITOR_WIN;UNITY_STANDALONE;UNITY_STANDALONE_WIN;UNITY_64;"
		+ "ENABLE_MONO;NET_4_6;ENABLE_PROFILER;ENABLE_UNITY_COLLECTIONS_CHECKS;CSHARP_7_OR_LATER;CSHARP_7_3_OR_NEWER";

	private static readonly string[] FrameworkLibraries =
	[
		"Microsoft.CSharp", "System.ComponentModel.Composition", "System.Core", "System.Data.DataSetExtensions", "System.Data", "System.Drawing",
		"System.IO.Compression.FileSystem", "System.IO.Compression", "System.Net.Http", "System.Numerics.Vectors", "System.Numerics",
		"System.Runtime.Serialization", "System.Runtime", "System.Transactions", "System.Xml.Linq", "System.Xml", "System", "mscorlib",
	];

	private readonly string data;
	private readonly string framework;
	private readonly string[] command;
	private readonly string languageVersion;

	/// <summary>
	/// The assemblies of the engine.
	/// </summary>
	public IReadOnlyList<string> EngineAssemblies { get; }

	/// <summary>
	/// The class library that the editor runs scripts with. In contrast to the one that the compiler reads, it has code.
	/// </summary>
	public string ClassLibrary { get; }

	/// <param name="data">The folder <c>Editor/Data</c> of an editor.</param>
	public UnityScriptCompiler(string data)
	{
		this.data = data;
		framework = FindFolder("UnityReferenceAssemblies/unity-4.8-api", "MonoBleedingEdge/lib/mono/4.7.1-api");
		ClassLibrary = FindFolder("MonoBleedingEdge/lib/mono/unityjit-win32", "MonoBleedingEdge/lib/mono/unityjit", "MonoBleedingEdge/lib/mono/4.5");
		EngineAssemblies = [.. Directory.EnumerateFiles(Path.Combine(data, "Managed", "UnityEngine"), "*.dll").Order(StringComparer.Ordinal)];
		string portable = Path.Combine(data, "DotNetSdkRoslyn", "csc.dll");
		command = File.Exists(portable) ? [Path.Combine(data, "NetCoreRuntime", "dotnet.exe"), "exec", portable] : [Path.Combine(data, "Tools", "Roslyn", "csc.exe")];
		Match version = EditorVersion.Match(data);
		languageVersion = !version.Success ? "9.0" : (int.Parse(version.Groups[1].Value), int.Parse(version.Groups[2].Value)) switch
		{
			( < 2020, _) or (2020, 1) => "7.3",
			(2020, _) or (2021, 1) => "8.0",
			_ => "9.0",
		};
	}

	/// <summary>
	/// Compiles one assembly.
	/// </summary>
	/// <param name="assembly">The assembly.</param>
	/// <param name="references">The other assemblies of the project that it can use.</param>
	/// <param name="folder">Where to put the library and the file with the arguments.</param>
	/// <param name="output">The path of the library.</param>
	/// <returns>The errors. There is a library if there are none.</returns>
	public async Task<IReadOnlyList<string>> Compile(ScriptAssembly assembly, IEnumerable<string> references, string folder, string output)
	{
		IEnumerable<string> libraries = FrameworkLibraries.Select(l => $"{l}.dll").Concat(assembly.Libraries).Distinct(StringComparer.OrdinalIgnoreCase).Select(l => Path.Combine(framework, l)).Where(File.Exists)
			.Concat(Directory.EnumerateFiles(Path.Combine(framework, "Facades"), "*.dll"));
		string response = Path.Combine(folder, $"{assembly.Name}.rsp");
		await File.WriteAllLinesAsync(response,
		[
			"-target:library", "-nostdlib+", "-unsafe+", "-optimize+", "-deterministic+", "-debug-", $"-langversion:{languageVersion}", "-warn:0", "-nologo", "-utf8output", "-preferreduilang:en-US",
			$"-define:{Symbols}",
			$"-out:\"{output}\"",
			.. libraries.Concat(EngineAssemblies).Concat(references).Select(r => $"-reference:\"{r}\""),
			.. Directory.EnumerateFiles(assembly.Folder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(s => $"\"{s}\""),
		], new UTF8Encoding(false));
		ProcessStartInfo start = new(command[0], [.. command[1..], "-noconfig", $"@{response}"]);
		start.RedirectStandardOutput = true;
		start.StandardOutputEncoding = Encoding.UTF8;
		using Process process = Process.Start(start)!;
		string text = await process.StandardOutput.ReadToEndAsync();
		await process.WaitForExitAsync();
		string[] errors = [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains(": error ", StringComparison.Ordinal) || l.StartsWith("error ", StringComparison.Ordinal)).Distinct()];
		return errors.Length == 0 && process.ExitCode != 0 ? [$"the compiler ended with {process.ExitCode}: {text}"] : errors;
	}

	/// <summary>
	/// Whether the editor has an assembly itself, so that a project cannot bring its own.
	/// </summary>
	public bool IsPartOfEditor(string name)
	{
		return EngineAssemblies.Any(e => Path.GetFileNameWithoutExtension(e).Equals(name, StringComparison.OrdinalIgnoreCase))
			|| File.Exists(Path.Combine(framework, $"{name}.dll"))
			|| File.Exists(Path.Combine(framework, "Facades", $"{name}.dll"));
	}

	private string FindFolder(params ReadOnlySpan<string> candidates)
	{
		foreach (string candidate in candidates)
		{
			string folder = Path.Combine(data, candidate);
			if (Directory.Exists(folder))
			{
				return folder;
			}
		}
		throw new DirectoryNotFoundException($"{data} is not the Data folder of a Unity editor with a known layout.");
	}

	[GeneratedRegex(@"(\d{4})\.(\d+)\.\d+[abfp]\d+")]
	private static partial Regex EditorVersion { get; }
}
