using AssetRipper.GUI.Web.SceneViewer;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// The scripts of the viewer page. Their own tests are the *.test.mjs files in the folder scripts and run in Node.
/// </summary>
/// <remarks>
/// A test file can import every script of the viewer with "./scene_viewer_name.js", because all of them are in one folder when it runs.
/// </remarks>
internal partial class SceneViewerScriptTests
{
	private const string TestResourcePrefix = "scene_viewer_scripts/";
	private const int OldestNode = 22;

	private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

	public static IEnumerable<string> GetScripts()
	{
		return SceneViewerEndpoints.ScriptUrls;
	}

	public static IEnumerable<string> GetTestFiles()
	{
		return typeof(SceneViewerScriptTests).Assembly.GetManifestResourceNames()
			.Where(name => name.StartsWith(TestResourcePrefix, StringComparison.Ordinal))
			.Select(name => name[TestResourcePrefix.Length..]);
	}

	/// <summary>
	/// Text from a game must never be read as HTML or code, and nothing comes from the internet.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(GetScripts))]
	public async Task ScriptHasNoForbiddenCall(string url)
	{
		string script = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded(url));

		using (Assert.Multiple())
		{
			foreach (string forbidden in (string[])["innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "http://", "https://"])
			{
				await Assert.That(script).DoesNotContain(forbidden);
			}
		}
	}

	[Test]
	[MethodDataSource(nameof(GetScripts))]
	public async Task ScriptOnlyUsesTextsThatExist(string url)
	{
		string script = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded(url));
		using JsonDocument texts = JsonDocument.Parse(SceneViewerTexts.ToJson());

		using (Assert.Multiple())
		{
			foreach (Match use in TextUse().Matches(script))
			{
				await Assert.That(texts.RootElement.TryGetProperty(use.Groups[1].Value, out _)).IsTrue().Because(use.Value);
			}
		}
	}

	[Test]
	[MethodDataSource(nameof(GetTestFiles))]
	public async Task NodeTestsPass(string testFile)
	{
		Skip.Unless(await GetNodeVersionAsync() >= OldestNode, $"Needs Node {OldestNode} or newer.");
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"SceneViewerScripts_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			foreach (string url in GetScripts())
			{
				await File.WriteAllBytesAsync(Path.Combine(folder, Path.GetFileName(url)), await StaticContentLoader.LoadEmbedded(url));
			}
			await File.WriteAllTextAsync(Path.Combine(folder, "package.json"), """{ "type": "module" }""");
			await using (Stream resource = typeof(SceneViewerScriptTests).Assembly.GetManifestResourceStream(TestResourcePrefix + testFile)!)
			await using (FileStream file = File.Create(Path.Combine(folder, testFile)))
			{
				await resource.CopyToAsync(file);
			}

			(int exitCode, string output) = await RunNodeAsync(folder, "--test", "--test-reporter=spec", testFile);

			await Assert.That(exitCode).IsEqualTo(0).Because(output);
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task NodeTestsAreFound()
	{
		await Assert.That(GetTestFiles()).Contains("format.test.mjs").And.Contains("state.test.mjs");
	}

	private static async Task<int> GetNodeVersionAsync()
	{
		try
		{
			(_, string version) = await RunNodeAsync(Path.GetTempPath(), "--version");
			return int.TryParse(version.TrimStart('v').Split('.')[0], out int major) ? major : 0;
		}
		catch (Win32Exception)
		{
			return 0;
		}
	}

	private static async Task<(int ExitCode, string Output)> RunNodeAsync(string folder, params string[] arguments)
	{
		ProcessStartInfo start = new("node", arguments);
		start.WorkingDirectory = folder;
		start.RedirectStandardOutput = true;
		start.RedirectStandardError = true;
		start.StandardOutputEncoding = Encoding.UTF8;
		start.StandardErrorEncoding = Encoding.UTF8;
		using Process process = Process.Start(start)!;
		Task<string> output = process.StandardOutput.ReadToEndAsync();
		Task<string> error = process.StandardError.ReadToEndAsync();
		using CancellationTokenSource timeout = new(Timeout);
		try
		{
			await process.WaitForExitAsync(timeout.Token);
		}
		catch (OperationCanceledException)
		{
			process.Kill(true);
			throw new TimeoutException($"Node did not finish in {Timeout}.");
		}
		return (process.ExitCode, await output + await error);
	}

	[GeneratedRegex(@"\btexts\.(\w+)")]
	private static partial Regex TextUse();
}
