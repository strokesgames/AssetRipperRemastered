using AssetRipper.GUI.Web.Pages;
using AssetRipper.GUI.Web.Paths;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// The slim bar at the very top of every page that announces a newer AssetRipperRemastered release.
/// </summary>
/// <remarks>
/// The bar is written hidden, and <c>update_notice.js</c> fills it in from <see cref="UpdateCheckEndpoints.StatusUrl"/>
/// and shows it only when an update is available. Without scripts, before the check has finished, and when it failed or is
/// turned off, nothing is visible. Dismissing the bar hides it until the browser tab is closed.
/// </remarks>
public static class UpdateNotice
{
	/// <summary>
	/// The id of the bar element.
	/// </summary>
	public const string ElementId = "update-notice";

	/// <summary>
	/// Writes the hidden bar and the deferred reference to its script.
	/// </summary>
	/// <param name="writer">The page writer.</param>
	public static void Write(TextWriter writer)
	{
		using (new Div(writer)
			.WithId(ElementId)
			.WithClass("alert alert-warning alert-dismissible rounded-0 border-0 border-bottom small py-2 mb-0")
			.WithRole("status")
			.WithHidden()
			.WithCustomAttribute("data-status-url", UpdateCheckEndpoints.StatusUrl)
			.End())
		{
			new Span(writer).WithClass("update-notice-message").Close();
			writer.Write(' ');
			// The address is set by the script, so the link goes nowhere until the bar is shown.
			new A(writer).WithClass("alert-link update-notice-link").WithNewTabAttributes().Close(Localization.UpdateAvailableDownload);
			new Button(writer)
				.WithType("button")
				.WithClass("btn-close py-2 update-notice-dismiss")
				.WithCustomAttribute("aria-label", Localization.UpdateAvailableDismiss.ToHtml())
				.Close();
		}
		new Script(writer).WithSrc(UpdateCheckEndpoints.ScriptUrl).WithDefer().Close();
	}
}
