using AssetRipper.GUI.Web.Paths;
using AssetRipper.Web.Content;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The page that shows a scene. The scripts fill it.
/// </summary>
/// <remarks>
/// Names come from the game, so nobody can trust them. The HTML writer escapes texts but not attributes, which is why every
/// attribute that is not a constant goes through <see cref="StringExtensions.ToHtml"/>.
/// </remarks>
/// <param name="name">The name of the scene.</param>
/// <param name="query">The part of the addresses that says which scene is meant.</param>
/// <param name="select">The path of the asset to select, or an empty string.</param>
internal sealed class SceneViewerPage(string name, string query, string select) : HtmlPage
{
	/// <summary>
	/// The style sheet of the page.
	/// </summary>
	public const string StyleUrl = "/css/scene_viewer.css";

	/// <summary>
	/// The script that starts everything.
	/// </summary>
	public const string ScriptUrl = "/js/scene_viewer_main.js";

	/// <summary>
	/// Only files of this program, and nothing that stands in the page itself.
	/// </summary>
	public const string SecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

	private const string ButtonClass = "btn btn-sm btn-dark";

	private readonly string title = string.IsNullOrWhiteSpace(name) ? Localization.SceneViewerUnnamed : name;

	/// <inheritdoc/>
	public override void Write(TextWriter writer)
	{
		base.Write(writer);
		using (new Html(writer).WithLang(Localization.CurrentLanguageCode).End())
		{
			using (new Head(writer).End())
			{
				new Meta(writer).WithCharset("utf-8").Close();
				new Meta(writer).WithName("viewport").WithContent("width=device-width, initial-scale=1.0").Close();
				new Title(writer).Close(title);
				OnlineDependencies.Bootstrap.WriteStyleSheetReference(writer);
				new Link(writer).WithRel("stylesheet").WithHref(StyleUrl).Close();
				new Script(writer).WithType("module").WithSrc(ScriptUrl).Close();
			}
			using (new Body(writer)
				.WithCustomAttribute("data-bs-theme", "dark")
				.WithCustomAttribute("data-query", query.ToHtml())
				.WithCustomAttribute("data-select", select.ToHtml())
				.WithCustomAttribute("data-texts", SceneViewerTexts.ToJson().ToHtml())
				.End())
			{
				WriteTop(writer);
				WriteMiddle(writer);
				new Footer(writer).WithId("sv-status").Close();
			}
		}
	}

	private void WriteTop(TextWriter writer)
	{
		using (new Header(writer).WithId("sv-top").End())
		{
			new A(writer).WithId("sv-back").WithClass(ButtonClass).WithHref(SceneViewerEndpoints.Urls.List).Close(Localization.SceneViewerBack);
			new H1(writer).WithId("sv-title").Close(title);
			using (new Div(writer).WithId("sv-mode").WithClass("btn-group").WithRole("group").End())
			{
				WriteModeButton(writer, "3d", true, Localization.SceneViewerMode3d);
				WriteModeButton(writer, "2d", false, Localization.SceneViewerMode2d);
			}
			using (new Label(writer).End())
			{
				new Span(writer).Close(Localization.SceneViewerLight);
				using (new Select(writer).WithId("sv-light").WithClass("form-select form-select-sm").End())
				{
					new Option(writer).WithValue("bright").Close(Localization.SceneViewerLightBright);
					new Option(writer).WithValue("game").Close(Localization.SceneViewerLightGame);
					new Option(writer).WithValue("colors").Close(Localization.SceneViewerLightColors);
				}
			}
			WriteSwitch(writer, "sv-fog", Localization.SceneViewerFog);
			WriteSwitch(writer, "sv-colors", Localization.SceneViewerVertexColors);
			new Button(writer).WithId("sv-help").WithClass(ButtonClass).WithType("button").WithCustomAttribute("aria-expanded", "false").Close(Localization.SceneViewerHelp);
		}
	}

	private void WriteMiddle(TextWriter writer)
	{
		using (new Main(writer).End())
		{
			using (new Aside(writer).WithId("sv-left").WithCustomAttribute("aria-label", Localization.SceneViewerObjects.ToHtml()).End())
			{
				new Input(writer).WithId("sv-search").WithClass("form-control form-control-sm").WithType("search").WithAutocomplete("off")
					.WithPlaceholder(Localization.SceneViewerSearch.ToHtml())
					.WithCustomAttribute("aria-label", Localization.SceneViewerSearch.ToHtml())
					.Close();
				new Div(writer).WithId("sv-tree").WithRole("tree").WithTabIndex("0").WithCustomAttribute("aria-label", Localization.SceneViewerObjects.ToHtml()).Close();
			}
			using (new Section(writer).WithId("sv-view").End())
			{
				new Canvas(writer).WithId("sv-canvas").WithTabIndex("0").WithCustomAttribute("aria-label", title.ToHtml()).Close();
				new Div(writer).WithId("sv-message").WithRole("status").Close();
				new Div(writer).WithId("sv-code").WithHidden("hidden").Close();
			}
			new Aside(writer).WithId("sv-panel").Close();
		}
	}

	private static void WriteModeButton(TextWriter writer, string mode, bool isPressed, string text)
	{
		new Button(writer).WithClass(ButtonClass).WithType("button")
			.WithCustomAttribute("data-mode", mode)
			.WithCustomAttribute("aria-pressed", isPressed ? "true" : "false")
			.Close(text);
	}

	private static void WriteSwitch(TextWriter writer, string id, string text)
	{
		using (new Label(writer).End())
		{
			new Input(writer).WithId(id).WithClass("form-check-input").WithType("checkbox").Close();
			new Span(writer).Close(text);
		}
	}
}
