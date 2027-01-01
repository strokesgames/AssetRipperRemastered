using AssetRipper.Assets.Bundles;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.Import.Skipping;

namespace AssetRipper.GUI.Web;

/// <summary>
/// Lists what was left out while a game was loaded or exported.
/// </summary>
/// <remarks>
/// Only the first items are listed, because one damaged file can contain thousands of assets. The log has all of them.
/// </remarks>
public static class SkippedItemList
{
	/// <summary>
	/// The largest number of items on a page.
	/// </summary>
	public const int Limit = 20;

	/// <summary>
	/// Gets the sentences about the first items of a report, or null if nothing was left out.
	/// </summary>
	public static IReadOnlyList<string>? GetLines(SkipReport? report)
	{
		SkippedItem[] items = report?.GetItems(Limit) ?? [];
		return items.Length == 0 ? null : Array.ConvertAll(items, item => item.ToString());
	}

	/// <summary>
	/// Writes what was left out while <paramref name="gameBundle"/> was loaded, or nothing if it was loaded completely.
	/// </summary>
	public static void WriteForLoading(TextWriter writer, GameBundle gameBundle)
	{
		SkipReport report = SkipReport.ForLoading(gameBundle);
		if (GetLines(report) is not { } lines)
		{
			return;
		}
		int count = report.Count;
		// The names come from the game. Without v-pre, Vue would run what is between double braces in them as a script.
		using (new Div(writer).WithClass("alert alert-warning mt-3 text-start").WithId("skipped-while-loading").WithCustomAttribute("v-pre").End())
		{
			new P(writer).WithClass("mb-2").Close(string.Format(Localization.SkippedWhileLoading, count));
			using (new Ul(writer).WithClass("mb-0 text-break").End())
			{
				foreach (string line in lines)
				{
					new Li(writer).Close(line);
				}
				if (count > lines.Count)
				{
					new Li(writer).Close(string.Format(Localization.SkippedMore, count - lines.Count));
				}
			}
		}
	}

	/// <summary>
	/// Writes the list of the export progress panel, which Vue fills from the export status.
	/// </summary>
	public static void WriteForExport(TextWriter writer)
	{
		using (new Div(writer).WithClass("mb-2").WithCustomAttribute("v-if", "export_job_seen && export_status.skipped_count > 0").End())
		{
			new P(writer).WithClass("mb-1").Close(Localization.SkippedWhileExporting);
			using (new Ul(writer).WithClass("mb-0 text-break").End())
			{
				new Li(writer).WithCustomAttribute("v-for", "line in export_status.skipped").Close("{{ line }}");
				new Li(writer).WithCustomAttribute("v-if", "export_status.skipped_count > export_status.skipped.length")
					.Close(string.Format(Localization.SkippedMore, "{{ export_status.skipped_count - export_status.skipped.length }}"));
			}
		}
	}
}
