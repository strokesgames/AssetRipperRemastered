using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Pages;
using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web;

[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(Commands.PathFormData))]
[JsonSerializable(typeof(Pages.AndroidImport.AndroidImportReport))]
[JsonSerializable(typeof(Pages.AndroidImport.AndroidImportApi.AndroidImportFormData))]
[JsonSerializable(typeof(ExportJobStatus))]
[JsonSerializable(typeof(ProjectRepairEditors))]
[JsonSerializable(typeof(ProjectRepairEndpoints.RepairFormData))]
[JsonSerializable(typeof(UpdateCheck.UpdateStatus))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}
