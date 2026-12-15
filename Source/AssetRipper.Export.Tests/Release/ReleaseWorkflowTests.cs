using System.Text.RegularExpressions;

namespace AssetRipper.Export.Tests.Release;

/// <summary>
/// Keeps the Remastered release workflow and the local packaging script in line with upstream's publish workflow.
/// </summary>
/// <remarks>
/// The release archives must match AssetRipper's: the same platforms, runners, files and archive formats.
/// When an upstream merge changes publish.yml, these tests show what the Remastered workflow has to follow.
/// </remarks>
internal partial class ReleaseWorkflowTests
{
	private const string UpstreamWorkflowPath = ".github/workflows/publish.yml";
	private const string ReleaseWorkflowPath = ".github/workflows/remastered-release.yml";
	private const string PackagingScriptPath = "Remastered/Tools/package-release.ps1";

	private static readonly string[] PublishProperties = ["-p:VersionSuffix=", "-p:DebugType=none", "-p:SatelliteResourceLanguages=en"];

	private static readonly string[] UpstreamZipPatterns = ["*.dll", "*.so", "*.dylib", "compile_time.txt"];

	[Test]
	public async Task ReleaseMatrixMatchesUpstreamPublishMatrix()
	{
		string[] upstream = GetMatrix(ReadRepositoryFile(UpstreamWorkflowPath));
		string[] release = GetMatrix(ReadRepositoryFile(ReleaseWorkflowPath));

		await Assert.That(upstream).IsNotEmpty();
		await Assert.That(release).IsEquivalentTo(upstream).Because("every platform AssetRipper releases is built on the same runner, with the same executable and archive format");
	}

	[Test]
	public async Task ReleaseArchivesTheSameFilesAsUpstream()
	{
		string upstream = ReadRepositoryFile(UpstreamWorkflowPath);
		string release = ReadRepositoryFile(ReleaseWorkflowPath);

		using (Assert.Multiple())
		{
			// Upstream's zip artifact takes the executable plus these patterns; the 7-Zip command packs the same set as the tar command.
			await Assert.That(GetZipPaths(upstream)).IsEquivalentTo(UpstreamZipPatterns).Because("a change to upstream's zip file list has to be copied into the 7-Zip command");
			await Assert.That(GetTarCommand(release)).IsEqualTo(GetTarCommand(upstream).Replace("\"AssetRipper_", "\"AssetRipperRemastered_", StringComparison.Ordinal));
			await Assert.That(GetZipCommand(release)).IsEqualTo(GetTarCommand(release).Replace("tar cvJf", "7z a -tzip -mm=Deflate -mx=9", StringComparison.Ordinal).Replace(".tar.xz\"", ".zip\"", StringComparison.Ordinal));
		}
	}

	[Test]
	public async Task ArchivesAreNamedAssetRipperRemastered()
	{
		string release = ReadRepositoryFile(ReleaseWorkflowPath);

		using (Assert.Multiple())
		{
			await Assert.That(release).Contains("AssetRipperRemastered_${{ matrix.config.name }}.zip");
			await Assert.That(release).Contains("AssetRipperRemastered_${{ matrix.config.name }}.tar.xz");
			await Assert.That(release).DoesNotContain("AssetRipper_${{");
			await Assert.That(ReadRepositoryFile(PackagingScriptPath)).Contains("\"AssetRipperRemastered_$($platform.Name)\"");
		}
	}

	[Test]
	public async Task WorkflowAndLocalScriptPublishWithTheSameProperties()
	{
		string publishLine = ReadRepositoryFile(ReleaseWorkflowPath).Split('\n').Single(line => line.TrimStart().StartsWith("run: dotnet publish", StringComparison.Ordinal));
		string script = ReadRepositoryFile(PackagingScriptPath);

		using (Assert.Multiple())
		{
			foreach (string property in PublishProperties)
			{
				await Assert.That(publishLine).Contains(property);
				await Assert.That(script).Contains(property);
			}
			await Assert.That(publishLine).Contains("-c Release -r ${{ matrix.config.runtime }}");
			await Assert.That(GetZipCommand(ReadRepositoryFile(ReleaseWorkflowPath))).Contains("-mm=Deflate -mx=9");
			await Assert.That(script).Contains("zip:compression-level=9");
		}
	}

	[Test]
	public async Task DraftReleaseIsOffByDefaultAndNeverPublishes()
	{
		string release = ReadRepositoryFile(ReleaseWorkflowPath);
		string[] lines = release.Split('\n');
		string[] releaseCommands = lines.Where(line => line.Contains("gh release", StringComparison.Ordinal)).ToArray();
		string draftCondition = lines.SkipWhile(line => line.Trim() != "draft-release:").First(line => line.TrimStart().StartsWith("if:", StringComparison.Ordinal));

		using (Assert.Multiple())
		{
			await Assert.That(DraftInputRegex().IsMatch(release)).IsTrue().Because("the draft_release input must default to false");
			await Assert.That(draftCondition).Contains("github.event_name == 'workflow_dispatch'").Because("a tag push must never create a release");
			await Assert.That(draftCondition).Contains("inputs.draft_release");
			await Assert.That(releaseCommands).Count().IsEqualTo(1);
			await Assert.That(releaseCommands.All(line => line.Contains("gh release create", StringComparison.Ordinal) && line.Contains("--draft", StringComparison.Ordinal))).IsTrue();
			await Assert.That(release).DoesNotContain("--draft=false");
		}
	}

	private static string[] GetMatrix(string workflow)
	{
		return MatrixEntryRegex().Matches(workflow)
			.Select(m => string.Join('|', m.Groups["name"].Value, m.Groups["os"].Value, m.Groups["runtime"].Value, m.Groups["executable"].Value, m.Groups["archive"].Value))
			.ToArray();
	}

	private static string[] GetZipPaths(string workflow)
	{
		return ZipPathRegex().Matches(workflow).Select(m => m.Groups["file"].Value).ToArray();
	}

	private static string GetTarCommand(string workflow)
	{
		return workflow.Split('\n').Single(line => line.Contains("tar cvJf", StringComparison.Ordinal)).Trim();
	}

	private static string GetZipCommand(string workflow)
	{
		return workflow.Split('\n').Single(line => line.Contains("7z a -tzip", StringComparison.Ordinal)).Trim();
	}

	private static string ReadRepositoryFile(string relativePath)
	{
		return File.ReadAllText(Path.Combine(FindRepositoryRoot(), relativePath)).Replace("\r\n", "\n", StringComparison.Ordinal);
	}

	private static string FindRepositoryRoot()
	{
		for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
		{
			if (File.Exists(Path.Combine(directory.FullName, UpstreamWorkflowPath)))
			{
				return directory.FullName;
			}
		}
		throw new DirectoryNotFoundException($"No folder above {AppContext.BaseDirectory} contains {UpstreamWorkflowPath}.");
	}

	[GeneratedRegex(@"^\s*-\s*\{\s*name:\s*(?<name>[^,\s]+),\s*os:\s*(?<os>[^,\s]+),\s*runtime:\s*(?<runtime>[^,\s]+),\s*executable:\s*(?<executable>[^,\s]+),\s*archive:\s*(?<archive>[^\s}]+)\s*\}", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
	private static partial Regex MatrixEntryRegex();

	[GeneratedRegex(@"^\s+\./Source/0Bins/AssetRipper\.GUI\.Free/Release/\$\{\{ matrix\.config\.runtime \}\}/publish/(?<file>\S+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
	private static partial Regex ZipPathRegex();

	[GeneratedRegex(@"draft_release:\n(?:\s+\w[\w-]*:.*\n)*?\s+default:\s*false\s*\n", RegexOptions.CultureInvariant)]
	private static partial Regex DraftInputRegex();
}
