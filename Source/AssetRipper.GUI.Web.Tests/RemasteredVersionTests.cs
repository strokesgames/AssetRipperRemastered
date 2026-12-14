using AssetRipper.GUI.Web.MCP;
using AssetRipper.GUI.Web.Pages;
using System.Reflection;

namespace AssetRipper.GUI.Web.Tests;

internal class RemasteredVersionTests
{
	private const string Commit = "0123456789abcdef0123456789abcdef01234567";

	[Test]
	public async Task ReleaseVersionKeepsTheUpstreamVersionAndAddsTheSuffixAndCommit()
	{
		RemasteredVersion version = RemasteredVersion.Parse($"2.0.0-remastered.1+{Commit}");

		using (Assert.Multiple())
		{
			await Assert.That(version.UpstreamVersion).IsEqualTo("2.0.0");
			await Assert.That(version.Suffix).IsEqualTo("remastered.1");
			await Assert.That(version.Commit).IsEqualTo(Commit);
			await Assert.That(version.IsRelease).IsTrue();
			await Assert.That(version.Version).IsEqualTo("2.0.0-remastered.1");
			await Assert.That(version.InformationalVersion).IsEqualTo($"2.0.0-remastered.1+{Commit}");
			await Assert.That(version.ShortCommit).IsEqualTo("012345678");
			await Assert.That(version.DisplayText).IsEqualTo("AssetRipperRemastered 2.0.0-remastered.1 (012345678)");
		}
	}

	[Test]
	public async Task BuildWithoutSuffixShowsTheUpstreamVersion()
	{
		RemasteredVersion version = RemasteredVersion.Parse($"2.0.0+{Commit}");

		using (Assert.Multiple())
		{
			await Assert.That(version.UpstreamVersion).IsEqualTo("2.0.0");
			await Assert.That(version.Suffix).IsNull();
			await Assert.That(version.IsRelease).IsFalse();
			await Assert.That(version.Version).IsEqualTo("2.0.0");
			await Assert.That(version.DisplayText).IsEqualTo("AssetRipperRemastered 2.0.0 (012345678)");
		}
	}

	[Test]
	[Arguments("2.0.0", "AssetRipperRemastered 2.0.0")]
	[Arguments("2.0.0-remastered.local", "AssetRipperRemastered 2.0.0-remastered.local")]
	[Arguments("2.0.0-remastered.ci.42+build.7", "AssetRipperRemastered 2.0.0-remastered.ci.42 (build.7)")]
	public async Task VersionsWithoutAHashAreShownAsTheyAre(string informationalVersion, string expected)
	{
		RemasteredVersion version = RemasteredVersion.Parse(informationalVersion);

		using (Assert.Multiple())
		{
			await Assert.That(version.DisplayText).IsEqualTo(expected);
			await Assert.That(version.InformationalVersion).IsEqualTo(informationalVersion);
		}
	}

	[Test]
	[Arguments(null)]
	[Arguments("")]
	[Arguments("version two")]
	[Arguments("2.0.0-<script>")]
	[Arguments("2.0.0+\"quoted\"")]
	public async Task UnreadableVersionsAreUnknown(string? informationalVersion)
	{
		RemasteredVersion version = RemasteredVersion.Parse(informationalVersion);

		using (Assert.Multiple())
		{
			await Assert.That(version.UpstreamVersion).IsEqualTo(RemasteredVersion.Unknown);
			await Assert.That(version.Suffix).IsNull();
			await Assert.That(version.Commit).IsNull();
			await Assert.That(version.DisplayText).IsEqualTo("AssetRipperRemastered Unknown");
		}
	}

	[Test]
	public async Task CurrentVersionIsBasedOnTheAssemblyVersion()
	{
		Version assemblyVersion = typeof(RemasteredVersion).Assembly.GetName().Version!;
		string? informationalVersion = typeof(RemasteredVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

		using (Assert.Multiple())
		{
			await Assert.That(RemasteredVersion.Current.UpstreamVersion).IsEqualTo($"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}");
			await Assert.That(RemasteredVersion.Current.InformationalVersion).IsEqualTo(informationalVersion);
		}
	}

	[Test]
	public async Task GetVersionStillReturnsAParsableAssemblyVersion()
	{
		string version = BuildTools.GetVersion();

		await Assert.That(System.Version.TryParse(version, out _)).IsTrue().Because("MCP clients may parse get_version as a plain version number");
	}

	[Test]
	public async Task GetRemasteredVersionReturnsTheFullVersion()
	{
		string version = RemasteredBuildTools.GetRemasteredVersion();

		using (Assert.Multiple())
		{
			await Assert.That(version).IsEqualTo(RemasteredVersion.Current.InformationalVersion);
			await Assert.That(version).StartsWith(RemasteredVersion.Current.UpstreamVersion);
		}
	}

	[Test]
	public async Task GetRemasteredVersionIsAnMcpTool()
	{
		MethodInfo method = typeof(RemasteredBuildTools).GetMethod(nameof(RemasteredBuildTools.GetRemasteredVersion))!;

		using (Assert.Multiple())
		{
			await Assert.That(typeof(RemasteredBuildTools).GetCustomAttribute<ModelContextProtocol.Server.McpServerToolTypeAttribute>()).IsNotNull();
			await Assert.That(method.GetCustomAttribute<ModelContextProtocol.Server.McpServerToolAttribute>()).IsNotNull();
		}
	}

	[Test]
	public async Task FooterShowsTheRemasteredVersion()
	{
		StringWriter writer = new();
		PrivacyPage.Instance.Write(writer);
		string html = writer.ToString();
		string footer = html[html.IndexOf("<footer", StringComparison.Ordinal)..];

		using (Assert.Multiple())
		{
			await Assert.That(footer).Contains(RemasteredVersion.Current.DisplayText);
			await Assert.That(footer).Contains($"title=\"{RemasteredVersion.Current.InformationalVersion}\"");
			await Assert.That(footer).Contains("/Licenses");
		}
	}
}
