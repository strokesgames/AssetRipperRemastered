using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Pages;

namespace AssetRipper.GUI.Web.Tests.ProjectRepair;

/// <summary>
/// The form on the commands page.
/// </summary>
internal class ProjectRepairFormTests
{
	private static readonly ProjectRepairEditors.Installation Editor = new("2022.3.62f3", "editors/2022.3.62f3");

	[Test]
	public async Task FormNamesTheEditorAndAsksBeforeUnityRuns()
	{
		string html = Render(new ProjectRepairEditors("2022.3.44f1", Editor, false, null, [Editor]), false);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("action=\"/Export/Repair\"");
			await Assert.That(html).Contains(Localization.RepairProjectNote);
			await Assert.That(html).Contains(string.Format(Localization.RepairEditorUsed, "2022.3.62f3"));
			await Assert.That(html).Contains(Localization.CheckRepairWithUnityDescription).Because("nobody can agree to something that is not said");
			await Assert.That(html).Contains("name=\"UseUnity\" value=\"true\"");
			await Assert.That(html).DoesNotContain("checked");
			await Assert.That(html).DoesNotContain("name=\"EditorPath\"");
			await Assert.That(html).DoesNotContain("text-warning");
		}
	}

	[Test]
	public async Task FieldForTheFolderSaysWhatItWants()
	{
		string html = Render(new ProjectRepairEditors("2022.3.44f1", Editor, false, null, [Editor]), false);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains($"for=\"repairExportPath\">{Localization.RepairExportFolder}</label>");
			await Assert.That(html).Contains("name=\"Path\" id=\"repairExportPath\"");
			await Assert.That(html).Contains(Localization.RepairExportFolderDescription);
			await Assert.That(html).Contains($"v-show=\"repair_path_is_wrong\">{Localization.RepairExportFolderWrong}</p>").Because("a grey button does not say what is wrong");
		}
	}

	[Test]
	public async Task CheckBoxIsSetForThoseWhoAgreedInTheSettings()
	{
		await Assert.That(Render(new ProjectRepairEditors("2022.3.44f1", Editor, false, null, [Editor]), true)).Contains("checked");
	}

	[Test]
	public async Task MissingEditorIsNamedAndCanBeGiven()
	{
		string html = Render(new ProjectRepairEditors("2019.4.26f1", null, false, "It is missing.", [Editor]), false);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains(string.Format(Localization.RepairEditorMissing, "2019.4.26f1"));
			await Assert.That(html).Contains("name=\"EditorPath\"");
			await Assert.That(html).Contains(Localization.UnityEditorPathDescription);
		}
	}

	[Test]
	public async Task WrongFolderFromTheSettingsIsNotCalledAMissingEditor()
	{
		string html = Render(new ProjectRepairEditors("2022.3.44f1", null, false, "The folder has no editor.", [Editor]) { IsGiven = true }, false);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("The folder has no editor.");
			await Assert.That(html).DoesNotContain(string.Format(Localization.RepairEditorMissing, "2022.3.44f1"));
			await Assert.That(html).Contains("name=\"EditorPath\"");
		}
	}

	[Test]
	public async Task OtherVersionIsAWarning()
	{
		string html = Render(new ProjectRepairEditors("2019.4.26f1", Editor, true, null, [Editor]), false);

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains(string.Format(Localization.RepairEditorOther, "2019.4.26f1"));
			await Assert.That(html).Contains("text-warning");
		}
	}

	[Test]
	public async Task PanelShowsTheReportOfARepairAndNeverCallsItAnExport()
	{
		StringWriter writer = new();
		ExportProgressPanel.Write(writer);
		string html = writer.ToString();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("/AuxiliaryFiles/ProjectRepair/RepairReport.md");
			await Assert.That(html.IndexOf("v-else-if=\"export_status.repair\"", StringComparison.Ordinal)).IsGreaterThan(0);
			await Assert.That(html.IndexOf("v-else-if=\"export_status.repair\"", StringComparison.Ordinal)).IsLessThan(html.IndexOf(Localization.ExportFailed, StringComparison.Ordinal));
		}
	}

	private static string Render(ProjectRepairEditors editors, bool useUnity)
	{
		StringWriter writer = new();
		ProjectRepairForm.Write(writer, editors, useUnity);
		return writer.ToString();
	}
}
