namespace AssetRipper.Export.UnityProjects;

/// <summary>
/// Connects an optional <see cref="ExportControl"/> to the steps of a Unity project export.
/// </summary>
/// <remarks>
/// The control is reached through the <see cref="ProjectExporter"/> events, so the export loop itself does not know it.
/// Every method does nothing when the control is null, which keeps an uncontrolled export identical to before.
/// </remarks>
internal static class ProjectExportControl
{
	/// <summary>
	/// Reports the export phases, the progress and the failed collections to <paramref name="control"/>, and adds a checkpoint after preparation and after every export collection.
	/// </summary>
	public static void Attach(ProjectExporter exporter, ExportControl? control)
	{
		if (control is null)
		{
			return;
		}
		exporter.EventExportPreparationStarted += () => control.SetPhase("Preparing export collections");
		exporter.EventExportPreparationFinished += control.Checkpoint;
		exporter.EventExportStarted += () => control.SetPhase("Exporting assets");
		exporter.EventExportCollectionFailed += control.ReportFailures;
		exporter.EventExportProgressUpdated += control.StepFinished;
	}

	/// <summary>
	/// Reports the post-exporter that is about to run, then calls <see cref="ExportControl.Checkpoint"/>.
	/// </summary>
	public static void BeforePostExporter(ExportControl? control, IPostExporter postExporter)
	{
		if (control is null)
		{
			return;
		}
		control.SetPhase($"Post-export: {postExporter.GetType().Name}");
		control.Checkpoint();
	}
}
