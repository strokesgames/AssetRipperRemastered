using AssetRipper.Export.Configuration;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.UpdateCheck;

namespace AssetRipper.GUI.Web.Pages.Settings;

/// <summary>
/// The tabs of the settings page and the Additional Features tab, which holds the settings AssetRipperRemastered adds.
/// </summary>
/// <remarks>
/// Both tabs are inside the one settings form, so the Save button posts every checkbox. A checkbox that is missing from the
/// post is read as unchecked, so splitting the settings into separate forms would reset the other tab on every save.
/// The General tab is upstream's settings layout, opened and closed around it by <see cref="WriteSettingsTabsStart"/> and
/// <see cref="WriteSettingsTabsEnd"/>.
/// </remarks>
partial class SettingsPage
{
	/// <summary>
	/// The id of the General tab panel.
	/// </summary>
	internal const string GeneralTabId = "settings-general";

	/// <summary>
	/// The id of the Additional Features tab panel.
	/// </summary>
	internal const string AdditionalFeaturesTabId = "settings-additional-features";

	// Remembers the open tab for the page that the Save button redirects to.
	private const string TabScript = """
		(function () {
			const key = 'AssetRipper.SettingsTab';
			document.querySelectorAll('#settings-tabs [data-bs-toggle="tab"]').forEach(function (button) {
				button.addEventListener('shown.bs.tab', function (event) {
					sessionStorage.setItem(key, event.target.id);
				});
			});
			const saved = sessionStorage.getItem(key);
			const button = saved ? document.getElementById(saved) : null;
			if (button && window.bootstrap) {
				window.bootstrap.Tab.getOrCreateInstance(button).show();
			}
		})();
		""";

	/// <summary>
	/// Writes the tab navigation and opens the General tab panel.
	/// </summary>
	private static void WriteSettingsTabsStart(TextWriter writer)
	{
		using (new Nav(writer).WithClass("nav nav-tabs mx-2").WithId("settings-tabs").WithRole("tablist").End())
		{
			WriteTabButton(writer, GeneralTabId, Localization.GeneralSettings, true);
			WriteTabButton(writer, AdditionalFeaturesTabId, Localization.AdditionalFeatures, false);
		}
		writer.Write($"<div class=\"tab-content\"><div class=\"tab-pane fade show active\" id=\"{GeneralTabId}\" role=\"tabpanel\" aria-labelledby=\"{GeneralTabId}-tab\" tabindex=\"0\">");
	}

	/// <summary>
	/// Closes the General tab panel and writes the Additional Features tab panel.
	/// </summary>
	private static void WriteSettingsTabsEnd(TextWriter writer)
	{
		writer.Write("</div>");
		using (new Div(writer)
			.WithClass("tab-pane fade")
			.WithId(AdditionalFeaturesTabId)
			.WithRole("tabpanel")
			.WithCustomAttribute("aria-labelledby", $"{AdditionalFeaturesTabId}-tab")
			.WithCustomAttribute("tabindex", "0")
			.End())
		{
			WriteAdditionalFeatures(writer);
		}
		writer.Write("</div>");
	}

	private static void WriteTabButton(TextWriter writer, string panelId, string title, bool active)
	{
		new Button(writer)
			.WithClass(active ? "nav-link active" : "nav-link")
			.WithId($"{panelId}-tab")
			.WithCustomAttribute("data-bs-toggle", "tab")
			.WithCustomAttribute("data-bs-target", $"#{panelId}")
			.WithType("button")
			.WithRole("tab")
			.WithCustomAttribute("aria-controls", panelId)
			.WithCustomAttribute("aria-selected", active ? "true" : "false")
			.Close(title);
	}

	private static void WriteAdditionalFeatures(TextWriter writer)
	{
		using (new Div(writer).WithClass("border rounded p-3 m-2").End())
		{
			new H2(writer).Close(Localization.AdditionalFeatures);
			WriteDescription(writer, Localization.AdditionalFeaturesDescription);

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.AdditionalFeaturesShaders);
				}
				using (new Div(writer).WithClass("col").End())
				{
					new P(writer).Close(Localization.ShaderAssetFormatDecompileBeta);
					WriteDescription(writer, Localization.AdditionalFeaturesShaderDecompilationNote);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForEnableShaderGraphReconstruction(writer, Localization.EnableShaderGraphReconstruction);
					WriteDescription(writer, Localization.EnableShaderGraphReconstructionDescription);
				}
			}

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.ScriptRecoveryOptions);
					WriteDescription(writer, Localization.ScriptRecoveryOptionsDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForJustMakeItCompile(writer, Localization.JustMakeItCompile);
					WriteDescription(writer, Localization.JustMakeItCompileDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForRestorePackageScriptReferences(writer, Localization.RestorePackageScriptReferences);
					WriteDescription(writer, Localization.RestorePackageScriptReferencesDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					new P(writer).WithClass("mb-0").Close($"{Localization.ScriptContentLevelTitle}: {Localization.ScriptContentLevel3}");
					WriteDescription(writer, Localization.ScriptContentLevel3Note);
					WriteDescription(writer, Localization.ScriptContentLevel3Description);
				}
			}

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.RepairProject);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForRepairExportedProject(writer, Localization.RepairExportedProject);
					WriteDescription(writer, Localization.RepairExportedProjectDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForCheckRepairWithUnity(writer, Localization.CheckRepairWithUnity);
					WriteDescription(writer, Localization.CheckRepairWithUnityDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteTextBoxForUnityEditorPath(writer);
					WriteDescription(writer, Localization.UnityEditorPathDescription);
				}
			}

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.AdditionalFeaturesMeshes);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForEnableStaticMeshSeparation(writer, Localization.EnableStaticMeshSeparation);
					WriteDescription(writer, Localization.EnableStaticMeshSeparationDescription);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForIncludeCharactersInModels(writer, Localization.IncludeCharactersInModels);
					WriteDescription(writer, Localization.IncludeCharactersInModelsDescription);
				}
			}

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.AdditionalFeaturesTextures);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForExportHdrTexturesAsExr(writer, Localization.ExportHdrTexturesAsExr);
					WriteDescription(writer, Localization.ExportHdrTexturesAsExrDescription);
				}
			}

			using (new Div(writer).WithClass("row mt-3").End())
			{
				using (new Div(writer).WithClass("col-12").End())
				{
					new H5(writer).Close(Localization.AdditionalFeaturesUpdates);
				}
				using (new Div(writer).WithClass("col").End())
				{
					WriteCheckBoxForCheckForUpdates(writer, Localization.CheckForUpdates);
					WriteDescription(writer, Localization.CheckForUpdatesDescription);
					WriteUpdateState(writer, UpdateCheckService.Shared);
				}
			}
		}
	}

	/// <summary>
	/// Writes how the update check of this run ended. Without this line, an up-to-date program shows nothing that tells the check exists.
	/// </summary>
	internal static void WriteUpdateState(TextWriter writer, UpdateCheckService service)
	{
		// Only a finished result is read here, because asking for the status would start the check.
		if (!service.IsEnabled || service.Result is not { } result)
		{
			return;
		}
		UpdateStatus status = UpdateStatus.FromResult(result);
		string? text = status.State switch
		{
			UpdateCheckState.UpToDate when status.CurrentVersion is not null => Localization.UpdateUpToDate.Replace("{0}", status.CurrentVersion, StringComparison.Ordinal),
			UpdateCheckState.UpdateAvailable => status.Message,
			UpdateCheckState.Failed => Localization.UpdateCheckFailed,
			_ => null,
		};
		if (text is not null)
		{
			WriteDescription(writer, text);
		}
	}

	private static void WriteTextBoxForUnityEditorPath(TextWriter writer)
	{
		new Label(writer).WithClass("form-label").WithFor(nameof(ExportSettings.UnityEditorPath)).Close(Localization.UnityEditorPath);
		new Input(writer)
			.WithType("text")
			.WithClass("form-control")
			.WithId(nameof(ExportSettings.UnityEditorPath))
			.WithName(nameof(ExportSettings.UnityEditorPath))
			.WithValue(Configuration.ExportSettings.UnityEditorPath.ToHtml())
			.Close();
	}

	private static void WriteDescription(TextWriter writer, string description)
	{
		new Div(writer).WithClass("form-text").Close(description);
	}

	/// <inheritdoc/>
	protected override void WriteScriptReferences(TextWriter writer)
	{
		base.WriteScriptReferences(writer);
		using (new Script(writer).End())
		{
			writer.Write(TabScript);
		}
	}
}
