using AssetRipper.GUI.Web.Paths;

namespace AssetRipper.GUI.Web.ExportJobs;

/// <summary>
/// The export progress panel on the commands page, with the Pause, Resume and Cancel buttons.
/// </summary>
/// <remarks>
/// The panel is a Vue template driven by <c>commands_page.js</c>. It is hidden by an inline style, which Vue's
/// <c>v-show</c> replaces, so without scripts the page looks and works as it did without the panel.
/// </remarks>
public static class ExportProgressPanel
{
	/// <summary>
	/// Writes the panel.
	/// </summary>
	public static void Write(TextWriter writer)
	{
		using (new Div(writer).WithId("export-progress").WithClass("card mb-3").WithStyle("display: none").WithCustomAttribute("v-show", "export_panel_visible").End())
		{
			using (new Div(writer).WithClass("card-body").End())
			{
				using (new P(writer).WithClass("mb-2").End())
				{
					new Span(writer).WithCustomAttribute("v-if", "!export_job_seen && repair_submitted").Close(Localization.RepairStarting);
					new Span(writer).WithCustomAttribute("v-else-if", "!export_job_seen").Close(Localization.ExportStarting);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Pausing'").Close(Localization.ExportPausing);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Paused'").Close(Localization.ExportPaused);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Cancelling'").Close(Localization.ExportCancelling);
					// The message below says how a repair ended. The texts for exports would say that the export failed or was cancelled.
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.repair").Close(Localization.RepairProject);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Cancelled'").Close(Localization.ExportCancelled);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Failed'").Close(Localization.ExportFailed);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Succeeded' && export_status.failed > 0").Close(Localization.ExportIncomplete);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Succeeded' && export_status.skipped_count > 0").Close(Localization.ExportFinishedWithErrors);
					new Span(writer).WithCustomAttribute("v-else-if", "export_status.state === 'Succeeded'").Close(Localization.ExportComplete);
					new Span(writer).WithCustomAttribute("v-else").Close("{{ export_status.phase }}");
					new Span(writer).WithClass("ms-2 text-muted").WithCustomAttribute("v-if", "export_job_seen && export_status.total > 0").Close("{{ export_status.current }} / {{ export_status.total }}");
				}

				using (new Div(writer).WithClass("progress mb-2")
					.WithRole("progressbar")
					.WithCustomAttribute("aria-label", Localization.ExportProgress.ToHtml())
					.WithCustomAttribute("aria-valuemin", "0")
					.WithCustomAttribute("aria-valuemax", "100")
					.WithCustomAttribute(":aria-valuenow", "export_percent")
					.End())
				{
					new Div(writer).WithClass("progress-bar")
						.WithCustomAttribute(":class", "{ 'progress-bar-striped progress-bar-animated': export_indeterminate }")
						// No width animation: the status is polled every half second, and an animation that is still running, or paused
						// in a background page, would show an old value instead of the current progress.
						.WithCustomAttribute(":style", "{ width: export_percent + '%', transition: 'none' }")
						.Close();
				}

				new P(writer).WithClass("mb-2 text-break").WithCustomAttribute("v-if", "export_job_seen && export_status.message").Close("{{ export_status.message }}");

				new P(writer).WithClass("mb-2 text-break").WithCustomAttribute("v-if", "export_job_seen && export_status.repair && export_status.repair !== 'NotRun'")
					.Close(string.Format(Localization.RepairReportPath, "{{ export_status.destination }}/AuxiliaryFiles/ProjectRepair/RepairReport.md"));

				SkippedItemList.WriteForExport(writer);

				using (new Div(writer).WithClass("btn-group").WithRole("group").End())
				{
					new Button(writer).WithType("button").WithClass("btn btn-secondary")
						.WithCustomAttribute(":disabled", "!export_can_pause")
						.WithCustomAttribute("@click", "pauseExport")
						.Close(Localization.ExportPause);
					new Button(writer).WithType("button").WithClass("btn btn-primary")
						.WithCustomAttribute(":disabled", "!export_can_resume")
						.WithCustomAttribute("@click", "resumeExport")
						.Close(Localization.ExportResume);
					new Button(writer).WithType("button").WithClass("btn btn-danger")
						.WithCustomAttribute(":disabled", "!export_can_cancel")
						.WithCustomAttribute("@click", "cancelExport")
						.Close(Localization.ExportCancel);
				}
			}
		}
	}
}
