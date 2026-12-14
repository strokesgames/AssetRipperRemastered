using AssetRipper.GUI.Web.UpdateCheck;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal class ReleaseSelectorTests
{
	[Test]
	public async Task EmptyListHasNoNewestRelease()
	{
		await Assert.That(ReleaseSelector.SelectNewest([])).IsNull();
	}

	[Test]
	public async Task DraftsAreSkippedEvenWhenTheyAreNewer()
	{
		LatestRelease? newest = ReleaseSelector.SelectNewest(
		[
			Release("v2.0.0-remastered.3", draft: true),
			Release("v2.0.0-remastered.2"),
		]);

		await Assert.That(newest?.Version.ToString()).IsEqualTo("2.0.0-remastered.2");
	}

	[Test]
	public async Task ListWithOnlyDraftsHasNoNewestRelease()
	{
		await Assert.That(ReleaseSelector.SelectNewest([Release("v2.0.0-remastered.1", draft: true)])).IsNull();
	}

	[Test]
	public async Task PreReleasesAreConsidered()
	{
		LatestRelease? newest = ReleaseSelector.SelectNewest(
		[
			Release("v2.0.0-remastered.2", prerelease: true),
			Release("v2.0.0-remastered.1"),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(newest?.Version.ToString()).IsEqualTo("2.0.0-remastered.2");
			await Assert.That(newest?.Url).IsEqualTo(ReleaseListJson.PageOf("v2.0.0-remastered.2"));
		}
	}

	[Test]
	public async Task NewestIsChosenByVersionNotByListOrder()
	{
		// GitHub lists releases newest first by date. A late fix for an older line must not hide the newer release.
		LatestRelease? newest = ReleaseSelector.SelectNewest(
		[
			Release("v2.0.0-remastered.9"),
			Release("v2.1.0-remastered.1"),
			Release("v2.0.1"),
		]);

		await Assert.That(newest?.Version.ToString()).IsEqualTo("2.1.0-remastered.1");
	}

	[Test]
	public async Task TagsThatAreNotVersionsAndNullEntriesAreIgnored()
	{
		LatestRelease? newest = ReleaseSelector.SelectNewest(
		[
			null,
			Release("nightly"),
			Release(null),
			Release("v3.0.0-beta"),
			Release("v2.0.0-remastered.1"),
		]);

		await Assert.That(newest?.Version.ToString()).IsEqualTo("2.0.0-remastered.1");
	}

	[Test]
	public async Task OfTwoEqualVersionsTheFirstListedWins()
	{
		LatestRelease? newest = ReleaseSelector.SelectNewest(
		[
			new GitHubRelease("v2.0.0-remastered.1", "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/first", false, false),
			new GitHubRelease("2.0.0-remastered.1", "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/second", false, false),
		]);

		await Assert.That(newest?.Url).IsEqualTo("https://github.com/strokesgames/AssetRipperRemastered/releases/tag/first");
	}

	[Test]
	[Arguments("https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.1", "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.1")]
	[Arguments("https://GitHub.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.1", "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.1")]
	[Arguments(null, ReleaseSelector.ReleasesPageUrl)]
	[Arguments("", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("/releases/tag/v2.0.0-remastered.1", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("http://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.1", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("https://github.com.example.com/releases", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("https://example.com/github.com/releases", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("https://user@github.com/releases", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("https://github.com:8443/releases", ReleaseSelector.ReleasesPageUrl)]
	[Arguments("javascript:alert(1)", ReleaseSelector.ReleasesPageUrl)]
	public async Task OnlyHttpsGitHubPagesAreUsedAsLinks(string? htmlUrl, string expected)
	{
		await Assert.That(ReleaseSelector.GetPageUrl(htmlUrl)).IsEqualTo(expected);
	}

	private static GitHubRelease Release(string? tag, bool draft = false, bool prerelease = false)
	{
		return new GitHubRelease(tag, tag is null ? null : ReleaseListJson.PageOf(tag), draft, prerelease);
	}
}
