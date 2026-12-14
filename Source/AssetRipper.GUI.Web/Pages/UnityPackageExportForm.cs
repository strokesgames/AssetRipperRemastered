namespace AssetRipper.GUI.Web.Pages;

/// <summary>
/// Writes the Export Unity Package button of the Commands page.
/// </summary>
/// <remarks>
/// It posts the same hidden fields as the other export buttons. The package export never clears the folder,
/// so unlike them the button does not turn red when the folder has files in it.
/// </remarks>
public static class UnityPackageExportForm
{
	/// <summary>
	/// Writes the form with its button.
	/// </summary>
	/// <param name="writer">The writer of the Commands page.</param>
	public static void Write(TextWriter writer)
	{
		using (new Form(writer).WithAction(UnityPackageCommands.ExportUrl).WithMethod("post").End())
		{
			new Input(writer).WithType("hidden").WithName("Path").WithCustomAttribute("v-model", "export_path").Close();
			new Input(writer).WithType("hidden").WithName("CreateSubfolder").WithCustomAttribute("v-model", "create_subfolder").Close();

			new Button(writer).WithCustomAttribute("v-if", "export_path === '' || export_path !== export_path.trim()").WithClass("btn btn-primary").WithCustomAttribute("disabled").Close(Localization.ExportUnityPackage);
			new Input(writer).WithCustomAttribute("v-else").WithType("submit").WithClass("btn btn-primary").WithValue(Localization.ExportUnityPackage).Close();
		}
	}
}
