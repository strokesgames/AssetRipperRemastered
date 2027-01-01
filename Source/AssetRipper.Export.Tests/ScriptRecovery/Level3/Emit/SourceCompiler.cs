using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Compiles C# with the compiler of the .NET SDK that runs the tests.
/// </summary>
internal static partial class SourceCompiler
{
	/// <summary>
	/// A class with an error inside a method. The compiler does not look into methods if anything around them is wrong, so this error
	/// must be there.
	/// </summary>
	private const string Canary = "internal static class Canary { private static void Sing() { int note = \"canary\"; } }";
	private const string CanaryError = "error CS0029: Cannot implicitly convert type 'string' to 'int'";

	/// <summary>
	/// Looks for errors in one file.
	/// </summary>
	/// <param name="source">The text of the file.</param>
	/// <param name="references">The assemblies that it can use, the core library included.</param>
	/// <param name="folder">A folder for the files of the compiler.</param>
	/// <param name="name">The name of the library.</param>
	/// <returns>
	/// The errors, without their positions, or null if the compiler gave up before it looked into the methods.
	/// </returns>
	public static async Task<List<string>?> FindErrors(string source, IEnumerable<string> references, string folder, string name)
	{
		List<string> errors = await Compile($"{source}\n{Canary}\n", references, folder, name);
		return errors.Remove(CanaryError) ? errors : null;
	}

	/// <summary>
	/// Compiles one file to a library in the same folder.
	/// </summary>
	/// <returns>The errors, without their positions. There is a library if there are none.</returns>
	/// <inheritdoc cref="FindErrors"/>
	public static async Task<List<string>> Compile(string source, IEnumerable<string> references, string folder, string name)
	{
		Directory.CreateDirectory(folder);
		string sourcePath = Path.Combine(folder, $"{name}.cs");
		await File.WriteAllTextAsync(sourcePath, AssemblyAttribute.Replace(source, ""));
		return await CompileFiles([sourcePath], references, folder, name);
	}

	/// <summary>
	/// Compiles files to a library.
	/// </summary>
	/// <param name="sources">The files.</param>
	/// <param name="references">The assemblies that they can use, the core library included.</param>
	/// <param name="folder">A folder that exists, for the library.</param>
	/// <param name="name">The name of the library.</param>
	/// <returns>The errors, without their positions. There is a library if there are none.</returns>
	public static async Task<List<string>> CompileFiles(IEnumerable<string> sources, IEnumerable<string> references, string folder, string name)
	{
		string responsePath = Path.Combine(folder, $"{name}.rsp");
		await File.WriteAllLinesAsync(responsePath,
		[
			"-target:library", "-nostdlib+", "-unsafe+", "-optimize+", "-langversion:9.0", "-warn:0", "-nologo", "-utf8output",
			$"-out:\"{Path.Combine(folder, $"{name}.dll")}\"",
			.. references.Select(r => $"-reference:\"{r}\""),
			.. sources.Select(s => $"\"{s}\""),
		]);
		string root = FindDotNet();
		string compiler = Directory.EnumerateFiles(Path.Combine(root, "sdk"), "csc.dll", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Last();
		ProcessStartInfo start = new(Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"), ["exec", compiler, "-noconfig", $"@{responsePath}"]);
		start.RedirectStandardOutput = true;
		start.StandardOutputEncoding = System.Text.Encoding.UTF8;
		using Process process = Process.Start(start)!;
		string output = await process.StandardOutput.ReadToEndAsync();
		await process.WaitForExitAsync();
		List<string> errors = [.. ErrorPattern.Matches(output).Select(m => m.Value.Trim())];
		// Without memory the compiler ends without a message, and that must not look like a source without errors.
		return process.ExitCode == 0 || errors.Count > 0 ? errors : throw new InvalidOperationException($"The compiler ended with {process.ExitCode}: {output}");
	}

	/// <summary>
	/// The folder of the runtime is <c>shared/Microsoft.NETCore.App/version</c> inside the folder of the SDK.
	/// </summary>
	private static string FindDotNet()
	{
		DirectoryInfo runtime = new(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
		return runtime.Parent!.Parent!.Parent!.FullName;
	}

	/// <summary>
	/// Attributes of the whole assembly, some of which only the compiler can write.
	/// </summary>
	[GeneratedRegex(@"^\[(assembly|module):.*$", RegexOptions.Multiline)]
	private static partial Regex AssemblyAttribute { get; }

	[GeneratedRegex(@"error CS\d+: .*")]
	private static partial Regex ErrorPattern { get; }
}
