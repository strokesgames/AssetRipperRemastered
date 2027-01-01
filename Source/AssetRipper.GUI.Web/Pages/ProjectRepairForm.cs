using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Paths;

namespace AssetRipper.GUI.Web.Pages;

/// <summary>
/// Writes the part of the Commands page that repairs a project after its export.
/// </summary>
public static class ProjectRepairForm
{
	private const string CheckBoxId = "repairUseUnity";
	private const string EditorPathId = "repairEditorPath";
	private const string ExportPathId = "repairExportPath";

	/// <summary>
	/// Writes the form, for the loaded game and the current settings.
	/// </summary>
	/// <param name="writer">The writer of the Commands page.</param>
	public static void Write(TextWriter writer)
	{
		Write(writer, ProjectRepairEditors.Find(GameFileLoader.ProjectVersion, GameFileLoader.Settings.ExportSettings.UnityEditorPath), GameFileLoader.Settings.ExportSettings.CheckRepairWithUnity);
	}

	/// <param name="writer">The writer of the Commands page.</param>
	/// <param name="editors">The editor that would be used.</param>
	/// <param name="useUnity">Whether the check box for Unity is set at the beginning.</param>
	internal static void Write(TextWriter writer, ProjectRepairEditors editors, bool useUnity)
	{
		using (new Form(writer).WithId("project-repair").WithClass("card mb-3").WithAction(ProjectRepairEndpoints.RepairUrl).WithMethod("post").End())
		{
			using (new Div(writer).WithClass("card-body").End())
			{
				new H5(writer).WithClass("card-title").Close(Localization.RepairProject);
				new P(writer).Close(Localization.RepairProjectNote);
				WriteEditor(writer, editors);
				new Label(writer).WithClass("form-label").WithCustomAttribute("for", ExportPathId).Close(Localization.RepairExportFolder);
				new Input(writer).WithType("text").WithClass("form-control").WithName("Path").WithId(ExportPathId)
					.WithCustomAttribute("aria-describedby", $"{ExportPathId}Note")
					.WithCustomAttribute("v-model", "repair_path")
					.WithCustomAttribute("@input", "handleRepairPathChange").Close();
				new P(writer).WithId($"{ExportPathId}Note").WithClass("mb-2 text-muted").Close(Localization.RepairExportFolderDescription);
				new P(writer).WithClass("mb-2 text-danger").WithStyle("display: none").WithCustomAttribute("v-show", "repair_path_is_wrong").Close(Localization.RepairExportFolderWrong);
				using (new Div(writer).WithClass("form-check mb-2").End())
				{
					Input checkBox = new Input(writer).WithType("checkbox").WithClass("form-check-input").WithName("UseUnity").WithValue("true").WithId(CheckBoxId)
						.WithCustomAttribute("aria-describedby", $"{CheckBoxId}Note");
					(useUnity ? checkBox.WithCustomAttribute("checked") : checkBox).Close();
					new Label(writer).WithClass("form-check-label").WithCustomAttribute("for", CheckBoxId).Close(Localization.CheckRepairWithUnity);
					new P(writer).WithId($"{CheckBoxId}Note").WithClass("mb-0 text-muted").Close(Localization.CheckRepairWithUnityDescription);
				}
				new Button(writer).WithType("submit").WithClass("btn btn-primary")
					.WithCustomAttribute(":disabled", "!repair_path_is_export || export_submitting || export_active")
					.Close(Localization.RepairProject);
			}
		}
	}

	private static void WriteEditor(TextWriter writer, ProjectRepairEditors editors)
	{
		if (editors.Editor is null)
		{
			string problem = editors.IsGiven && editors.Problem is not null ? editors.Problem : string.Format(Localization.RepairEditorMissing, editors.ProjectVersion);
			new P(writer).WithClass("mb-2 text-warning").Close(problem.ToHtml());
			// The settings cannot be changed while a game is loaded, so the form has a field of its own.
			new Label(writer).WithClass("form-label").WithCustomAttribute("for", EditorPathId).Close(Localization.UnityEditorPath);
			new Input(writer).WithType("text").WithClass("form-control").WithName("EditorPath").WithId(EditorPathId)
				.WithCustomAttribute("aria-describedby", $"{EditorPathId}Note").Close();
			new P(writer).WithId($"{EditorPathId}Note").WithClass("mb-2 text-muted").Close(Localization.UnityEditorPathDescription);
			return;
		}
		string text = string.Format(Localization.RepairEditorUsed, editors.Editor.Version);
		if (editors.IsOtherVersion)
		{
			text = $"{text} {string.Format(Localization.RepairEditorOther, editors.ProjectVersion)}";
		}
		new P(writer).WithClass(editors.IsOtherVersion ? "mb-2 text-warning" : "mb-2").Close(text.ToHtml());
	}
}
