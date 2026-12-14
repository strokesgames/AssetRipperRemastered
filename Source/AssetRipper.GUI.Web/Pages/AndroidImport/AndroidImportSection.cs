using AssetRipper.GUI.Web.Paths;

namespace AssetRipper.GUI.Web.Pages.AndroidImport;

/// <summary>
/// Writes the "Android game (APK + OBB)" section of the Commands page.
/// </summary>
/// <remarks>
/// The section is a Vue template driven by <c>android_import.js</c>, which <c>commands_page.js</c> includes as a mixin.
/// Every change to the paths is checked through <see cref="AndroidImportApi.ValidateUrl"/>, and the Load button posts
/// a form to <see cref="AndroidImportApi.LoadUrl"/>, like the other load commands, so the browser shows the usual
/// progress while the game loads.
/// </remarks>
public static class AndroidImportSection
{
	/// <summary>
	/// The id of the section element.
	/// </summary>
	public const string ElementId = "android-import";

	/// <summary>
	/// Writes the section.
	/// </summary>
	/// <param name="writer">The page writer.</param>
	public static void Write(TextWriter writer)
	{
		using (new Div(writer).WithId(ElementId).WithClass("mt-4").End())
		{
			new H5(writer).Close(Localization.AndroidImportTitle);
			new P(writer).WithClass("text-body-secondary").Close(Localization.AndroidImportDescription);

			WriteApkRow(writer);
			WriteObbRows(writer);

			using (new P(writer).End())
			{
				new Button(writer).WithType("button").WithClass("btn btn-secondary")
					.WithCustomAttribute("@click", "handleAndroidAddObb")
					.Close(Localization.AndroidImportAddObb);
			}

			new P(writer).WithClass("text-danger").WithCustomAttribute("v-if", "android_request_failed").Close(Localization.AndroidImportRequestFailed);

			WriteReportTable(writer);
			WriteLoadForm(writer);
		}
	}

	/// <summary>
	/// Writes the reference to the section script. It must come before <c>commands_page.js</c>, which uses it.
	/// </summary>
	/// <param name="writer">The page writer.</param>
	public static void WriteScriptReference(TextWriter writer)
	{
		new Script(writer).WithSrc(AndroidImportApi.ScriptUrl).Close();
	}

	private static void WriteApkRow(TextWriter writer)
	{
		using (new Div(writer).WithClass("input-group mb-2").End())
		{
			new Span(writer).WithClass("input-group-text").Close(Localization.AndroidImportRoleApk);
			new Input(writer).WithClass("form-control").WithType("text")
				.WithPlaceholder(Localization.AndroidImportApkPath.ToHtml())
				.WithCustomAttribute("v-model", "android_apk_path")
				.WithCustomAttribute("@input", "handleAndroidInputChange").Close();
			if (Dialogs.Supported)
			{
				new Button(writer).WithType("button").WithClass("btn btn-success")
					.WithCustomAttribute("@click", "handleAndroidSelectApk")
					.Close(Localization.SelectFile);
			}
		}
	}

	private static void WriteObbRows(TextWriter writer)
	{
		using (new Div(writer).WithClass("input-group mb-2")
			.WithCustomAttribute("v-for", "(obb, index) in android_obb_paths")
			.WithCustomAttribute(":key", "index").End())
		{
			new Span(writer).WithClass("input-group-text").Close(Localization.AndroidImportObbLabel);
			new Input(writer).WithClass("form-control").WithType("text")
				.WithPlaceholder(Localization.AndroidImportObbPath.ToHtml())
				.WithCustomAttribute("v-model", "android_obb_paths[index]")
				.WithCustomAttribute("@input", "handleAndroidInputChange").Close();
			if (Dialogs.Supported)
			{
				new Button(writer).WithType("button").WithClass("btn btn-success")
					.WithCustomAttribute("@click", "handleAndroidSelectObb(index)")
					.Close(Localization.SelectFile);
			}
			new Button(writer).WithType("button").WithClass("btn btn-outline-danger")
				.WithCustomAttribute("@click", "handleAndroidRemoveObb(index)")
				.Close(Localization.Remove);
		}
	}

	private static void WriteReportTable(TextWriter writer)
	{
		using (new Table(writer).WithClass("table table-sm align-middle").WithCustomAttribute("v-if", "android_report").End())
		{
			using (new Thead(writer).End())
			{
				using (new Tr(writer).End())
				{
					new Th(writer).Close(Localization.AndroidImportColumnFile);
					new Th(writer).Close(Localization.AndroidImportColumnRole);
					new Th(writer).Close(Localization.AndroidImportColumnPackage);
					new Th(writer).Close(Localization.AndroidImportColumnVersionCode);
					new Th(writer).Close(Localization.AndroidImportColumnStatus);
				}
			}
			using (new Tbody(writer).End())
			{
				using (new Tr(writer)
					.WithCustomAttribute("v-for", "(file, fileIndex) in android_report.files")
					.WithCustomAttribute(":key", "fileIndex").End())
				{
					new Td(writer).WithCustomAttribute(":title", "file.path").Close("{{ file.fileName || file.path }}");
					using (new Td(writer).WithClass("text-nowrap").End())
					{
						new Span(writer).WithCustomAttribute("v-if", "file.kind === 'apk'").Close(Localization.AndroidImportRoleApk);
						new Span(writer).WithCustomAttribute("v-else-if", "file.role === 'main'").Close(Localization.AndroidImportRoleMain);
						new Span(writer).WithCustomAttribute("v-else-if", "file.role === 'patch'").Close(Localization.AndroidImportRolePatch);
						new Span(writer).WithCustomAttribute("v-else").Close(Localization.AndroidImportRoleUnassigned);
					}
					new Td(writer).Close("{{ file.packageName }}");
					using (new Td(writer).End())
					{
						new Span(writer).Close("{{ file.versionCode }}");
						new Small(writer).WithClass("text-body-secondary").WithCustomAttribute("v-if", "file.versionName").Close(" ({{ file.versionName }})");
					}
					using (new Td(writer).End())
					{
						new Span(writer).WithClass("badge text-bg-danger").WithCustomAttribute("v-if", "file.status === 'error'").Close(Localization.Error);
						new Span(writer).WithClass("badge text-bg-warning").WithCustomAttribute("v-else-if", "file.status === 'warning'").Close(Localization.AndroidImportStatusWarning);
						new Span(writer).WithClass("badge text-bg-success").WithCustomAttribute("v-else").Close(Localization.AndroidImportStatusOk);
						using (new Ul(writer).WithClass("mb-0 small").WithCustomAttribute("v-if", "file.messages.length").End())
						{
							new Li(writer)
								.WithCustomAttribute("v-for", "(message, messageIndex) in file.messages")
								.WithCustomAttribute(":key", "messageIndex")
								.WithCustomAttribute(":class", "message.severity === 'error' ? 'text-danger' : 'text-warning'")
								.Close("{{ message.text }}");
						}
					}
				}
			}
		}
	}

	private static void WriteLoadForm(TextWriter writer)
	{
		using (new Form(writer).WithAction(AndroidImportApi.LoadUrl).WithMethod("post").End())
		{
			new Input(writer).WithType("hidden").WithName(AndroidImportApi.ApkField).WithCustomAttribute(":value", "android_apk_path").Close();
			new Input(writer).WithType("hidden").WithName(AndroidImportApi.ObbField)
				.WithCustomAttribute("v-for", "(obb, index) in android_obb_paths")
				.WithCustomAttribute(":key", "index")
				.WithCustomAttribute(":value", "obb").Close();

			new Input(writer).WithCustomAttribute("v-if", "androidCanLoad").WithType("submit").WithClass("btn btn-primary").WithValue(Localization.MenuLoad.ToHtml()).Close();
			new Button(writer).WithCustomAttribute("v-else").WithClass("btn btn-primary").WithCustomAttribute("disabled").Close(Localization.MenuLoad);
		}
	}
}
