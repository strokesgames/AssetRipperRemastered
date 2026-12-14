using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages;
using AssetRipper.GUI.Web.Pages.Settings;
using AssetRipper.GUI.Web.UpdateCheck;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal partial class UpdateNoticeTests
{
	[Test]
	public async Task NoticeIsWrittenHiddenWithItsStatusRoute()
	{
		string opening = OpeningTag(WriteNotice());

		using (Assert.Multiple())
		{
			await Assert.That(opening).Contains("id=\"update-notice\"");
			await Assert.That(opening).Contains("hidden").Because("nothing may show before the script has seen an available update");
			await Assert.That(opening).Contains("role=\"status\"");
			await Assert.That(opening).Contains("alert alert-warning");
			await Assert.That(opening).Contains($"data-status-url=\"{UpdateCheckEndpoints.StatusUrl}\"");
		}
	}

	[Test]
	public async Task DownloadLinkOpensANewTabWithoutReferrer()
	{
		Match link = AnchorRegex().Match(WriteNotice());

		using (Assert.Multiple())
		{
			await Assert.That(link.Success).IsTrue();
			await Assert.That(link.Value).Contains("target=\"_blank\"");
			await Assert.That(link.Value).Contains("rel=\"noopener noreferrer\"");
			await Assert.That(link.Value).DoesNotContain("href=").Because("the script sets the address only when an update is available");
			await Assert.That(link.Value).Contains($">{WebUtility.HtmlEncode(Localization.UpdateAvailableDownload)}</a>");
		}
	}

	[Test]
	public async Task DismissButtonIsLabelledAndDoesNotSubmit()
	{
		Match button = ButtonRegex().Match(WriteNotice());

		using (Assert.Multiple())
		{
			await Assert.That(button.Success).IsTrue();
			await Assert.That(button.Value).Contains("type=\"button\"");
			await Assert.That(button.Value).Contains($"aria-label=\"{WebUtility.HtmlEncode(Localization.UpdateAvailableDismiss)}\"");
			await Assert.That(button.Value).Contains("update-notice-dismiss");
		}
	}

	[Test]
	public async Task ScriptIsReferencedDeferred()
	{
		Match script = ScriptRegex().Match(WriteNotice());

		using (Assert.Multiple())
		{
			await Assert.That(script.Success).IsTrue();
			await Assert.That(script.Value).Contains($"src=\"{UpdateCheckEndpoints.ScriptUrl}\"");
			await Assert.That(script.Value).Contains("defer").Because("the script must not hold up the page");
		}
	}

	[Test]
	public async Task EveryPageHasTheNoticeAboveTheNavigation()
	{
		DefaultPage[] pages = [PrivacyPage.Instance, LicensesPage.Instance, CommandsPage.Instance, SettingsPage.Instance, PremiumFeaturesPage.Instance];
		using (Assert.Multiple())
		{
			foreach (DefaultPage page in pages)
			{
				StringWriter writer = new();
				page.Write(writer);
				string html = writer.ToString();
				int notice = html.IndexOf("id=\"update-notice\"", StringComparison.Ordinal);
				int header = html.IndexOf("<header", StringComparison.Ordinal);
				int body = html.IndexOf("<body", StringComparison.Ordinal);

				await Assert.That(notice).IsGreaterThan(body).Because($"{page.GetType().Name} has the notice inside the body");
				await Assert.That(notice).IsLessThan(header).Because($"{page.GetType().Name} has the notice above the navigation");
				await Assert.That(html).Contains($"src=\"{UpdateCheckEndpoints.ScriptUrl}\"");
				await Assert.That(CountOccurrences(html, "id=\"update-notice\"")).IsEqualTo(1);
			}
		}
	}

	[Test]
	public async Task ScriptIsEmbeddedAndOnlyShowsAnAvailableUpdate()
	{
		string script = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded(UpdateCheckEndpoints.ScriptUrl));

		using (Assert.Multiple())
		{
			await Assert.That(script).Contains("getElementById('update-notice')");
			await Assert.That(script).Contains("data-status-url");
			await Assert.That(script).Contains("status.updateAvailable === true");
			await Assert.That(script).Contains("status.state === 'Pending'");
			await Assert.That(script).Contains("startsWith('https://github.com/')");
			await Assert.That(script).Contains("textContent").Because("the message is inserted as text, never as markup");
			await Assert.That(script).DoesNotContain("innerHTML");
			await Assert.That(script).Contains("sessionStorage");
		}
	}

	[Test]
	public async Task PrivacyPageExplainsTheCheckAndHowToTurnItOff()
	{
		StringWriter writer = new();
		PrivacyPage.Instance.WriteInnerContent(writer);
		string text = Localization.PrivacyUpdateCheck;

		using (Assert.Multiple())
		{
			await Assert.That(writer.ToString()).Contains(WebUtility.HtmlEncode(text));
			await Assert.That(text).Contains("api.github.com");
			await Assert.That(text).Contains("User-Agent");
			await Assert.That(text).Contains(Localization.CheckForUpdates);
			await Assert.That(text).Contains(Localization.SaveSettingsToDisk).Because("clearing the setting lasts past a restart only when settings are saved to disk");
			await Assert.That(text).Contains("IP address").Because("GitHub sees the address of every request, so the privacy text must say so");
			await Assert.That(text).Contains("--no-update-check");
		}
	}

	[Test]
	public async Task NoticeTextHasBothPlaceholders()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Localization.UpdateAvailableMessage).Contains("{0}");
			await Assert.That(Localization.UpdateAvailableMessage).Contains("{1}");
			await Assert.That(Localization.UpdateAvailableMessage).Contains("AssetRipperRemastered");
		}
	}

	private static string WriteNotice()
	{
		StringWriter writer = new();
		UpdateNotice.Write(writer);
		return writer.ToString();
	}

	private static string OpeningTag(string html)
	{
		int end = html.IndexOf('>', StringComparison.Ordinal);
		return end < 0 ? html : html[..(end + 1)];
	}

	private static int CountOccurrences(string text, string value)
	{
		int count = 0;
		for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
		{
			count++;
		}
		return count;
	}

	[GeneratedRegex("<a[^>]*>[^<]*</a>")]
	private static partial Regex AnchorRegex();

	[GeneratedRegex("<button[^>]*>")]
	private static partial Regex ButtonRegex();

	[GeneratedRegex("<script[^>]*>")]
	private static partial Regex ScriptRegex();
}
