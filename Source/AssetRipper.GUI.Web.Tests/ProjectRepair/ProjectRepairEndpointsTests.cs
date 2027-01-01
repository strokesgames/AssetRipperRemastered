using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Primitives;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.ProjectRepair;

/// <summary>
/// The routes that repair a project.
/// </summary>
internal class ProjectRepairEndpointsTests
{
	[Test]
	[NotInParallel(nameof(ProjectRepairJob.LastResult))]
	public async Task ReportIsTheTextOfTheFile()
	{
		(string cacheControl, string? contentType, string body) = await Invoke(ProjectRepairEndpoints.HandleReport);

		using (Assert.Multiple())
		{
			await Assert.That(body).IsEqualTo(ProjectRepairJob.LastResult.ToJson());
			await Assert.That(contentType).StartsWith("application/json");
			await Assert.That(cacheControl).IsEqualTo("no-store, max-age=0");
			await Assert.That(JsonDocument.Parse(body).RootElement.GetProperty("outcome").GetString()).IsNotNull();
		}
	}

	[Test]
	public async Task EditorsWithoutAGameAreOnlyAList()
	{
		(_, string? contentType, string body) = await Invoke(ProjectRepairEndpoints.HandleEditors);
		JsonElement json = JsonDocument.Parse(body).RootElement;

		using (Assert.Multiple())
		{
			await Assert.That(contentType).StartsWith("application/json");
			await Assert.That(string.Join(' ', json.EnumerateObject().Select(property => property.Name))).IsEqualTo("project_version editor is_other_version problem installed");
			await Assert.That(json.GetProperty("project_version").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(json.GetProperty("editor").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(json.GetProperty("problem").GetString()).IsEqualTo("No game is loaded.");
			await Assert.That(json.GetProperty("installed").ValueKind).IsEqualTo(JsonValueKind.Array);
		}
	}

	[Test]
	public async Task EditorIsWrittenWithTheNamesOfTheDesign()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"RepairEditors_{Guid.NewGuid():N}", "2022.3.62f3");
		try
		{
			foreach (string file in (string[])["Editor/Unity.exe", "Editor/Data/Tools/Roslyn/csc.exe", "Editor/Data/Managed/UnityEngine/UnityEngine.dll"])
			{
				string path = Path.Combine(folder, file);
				Directory.CreateDirectory(Path.GetDirectoryName(path)!);
				File.WriteAllText(path, "");
			}

			ProjectRepairEditors editors = ProjectRepairEditors.Find(UnityVersion.Parse("2022.3.44f1"), folder);
			JsonElement editor = JsonSerializer.SerializeToElement(editors, AppJsonSerializerContext.Default.ProjectRepairEditors).GetProperty("editor");

			using (Assert.Multiple())
			{
				await Assert.That(editors.ProjectVersion).IsEqualTo("2022.3.44f1");
				await Assert.That(editors.IsOtherVersion).IsFalse();
				await Assert.That(editor.GetProperty("version").GetString()).IsEqualTo("2022.3.62f3");
				await Assert.That(editor.GetProperty("folder").GetString()).IsEqualTo(folder.Replace('\\', '/'));
				await Assert.That(ProjectRepairEditors.Find(UnityVersion.Parse("2020.3.48f1"), folder).IsOtherVersion).IsTrue();
				await Assert.That(ProjectRepairEditors.Find(UnityVersion.Parse("2022.3.44f1"), "relative").Problem).IsNotNull();
			}
		}
		finally
		{
			Directory.Delete(Path.GetDirectoryName(folder)!, true);
		}
	}

	[Test]
	[Arguments("export", "true", "editors/2022", true, "editors/2022")]
	[Arguments("export", null, null, false, null)]
	[Arguments("export", "false", " ", false, "")]
	[Arguments("export", "on", "", false, "")]
	public async Task UnityOnlyRunsIfTheFormSaysSo(string path, string? useUnity, string? editorPath, bool expectedUseUnity, string? expectedEditorPath)
	{
		Dictionary<string, StringValues> fields = new();
		fields.Add("Path", path);
		if (useUnity is not null)
		{
			fields.Add("UseUnity", useUnity);
		}
		if (editorPath is not null)
		{
			fields.Add("EditorPath", editorPath);
		}

		await Assert.That(ProjectRepairEndpoints.ReadOptions(new FormCollection(fields))).IsEqualTo(new ProjectRepairOptions(path, expectedEditorPath, expectedUseUnity));
	}

	/// <summary>
	/// Windows has a command that copies a path, and it puts quotes around it.
	/// </summary>
	[Test]
	public async Task QuotesAroundAPathAreTakenOff()
	{
		Dictionary<string, StringValues> fields = new();
		fields.Add("Path", " \"my export\" ");
		fields.Add("EditorPath", "\"my editor\"");

		await Assert.That(ProjectRepairEndpoints.ReadOptions(new FormCollection(fields))).IsEqualTo(new ProjectRepairOptions("my export", "my editor", false));
	}

	[Test]
	public async Task FormWithoutAFolderStartsNothing()
	{
		Dictionary<string, StringValues> fields = new();
		await Assert.That(ProjectRepairEndpoints.ReadOptions(new FormCollection(fields))).IsNull();
		fields.Add("Path", " ");
		await Assert.That(ProjectRepairEndpoints.ReadOptions(new FormCollection(fields))).IsNull();
	}

	private static async Task<(string CacheControl, string? ContentType, string Body)> Invoke(Func<HttpContext, Task> handler)
	{
		using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
		DefaultHttpContext context = new();
		context.RequestServices = services;
		using MemoryStream body = new();
		context.Response.Body = body;

		await handler(context);

		return (context.Response.Headers.CacheControl.ToString(), context.Response.ContentType, Encoding.UTF8.GetString(body.ToArray()));
	}
}
