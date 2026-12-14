using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.Pages;
using AssetRipper.GUI.Web.Pages.AndroidImport;
using AssetRipper.Import.Platforms.Android;
using AssetRipper.IO.Files;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests;

internal class AndroidImportApiTests
{
	private const string ApkPath = "/files/game.apk";
	private const string MainPath = "/files/main.5.com.example.game.obb";

	private static byte[] Zip(params string[] entries)
	{
		using MemoryStream stream = new();
		using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
		{
			foreach (string name in entries)
			{
				using Stream entryStream = archive.CreateEntry(name).Open();
				entryStream.WriteByte(1);
			}
		}
		return stream.ToArray();
	}

	/// <summary>
	/// An APK without a manifest (so it gets one warning) and a main OBB with a conventional name.
	/// </summary>
	private static VirtualFileSystem CreateFiles()
	{
		VirtualFileSystem fileSystem = new();
		fileSystem.Directory.Create("/files");
		fileSystem.File.WriteAllBytes(ApkPath, Zip("META-INF/MANIFEST.MF", "assets/bin/Data/level0"));
		fileSystem.File.WriteAllBytes(MainPath, Zip("assets/bin/Data/level1"));
		return fileSystem;
	}

	private static async Task<(int StatusCode, string? ContentType, JsonElement Body)> PostValidate(string form, FileSystem fileSystem)
	{
		DefaultHttpContext context = new();
		context.RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider();
		context.Request.Method = "POST";
		context.Request.ContentType = "application/x-www-form-urlencoded";
		context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(form));
		MemoryStream responseBody = new();
		context.Response.Body = responseBody;

		await AndroidImportApi.ValidateAsync(context, fileSystem);

		using JsonDocument document = JsonDocument.Parse(responseBody.ToArray());
		return (context.Response.StatusCode, context.Response.ContentType, document.RootElement.Clone());
	}

	private static string Form(string apk, params string[] obbs)
	{
		StringBuilder builder = new($"{AndroidImportApi.ApkField}={Uri.EscapeDataString(apk)}");
		foreach (string obb in obbs)
		{
			builder.Append($"&{AndroidImportApi.ObbField}={Uri.EscapeDataString(obb)}");
		}
		return builder.ToString();
	}

	[Test]
	public async Task ValidateReturnsTheDocumentedJson()
	{
		(int statusCode, string? contentType, JsonElement body) = await PostValidate(Form(ApkPath, MainPath, " "), CreateFiles());

		JsonElement apk = body.GetProperty("files")[0];
		JsonElement main = body.GetProperty("files")[1];
		JsonElement apkMessage = apk.GetProperty("messages")[0];
		using (Assert.Multiple())
		{
			await Assert.That(statusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(contentType).StartsWith("application/json");
			await Assert.That(body.GetProperty("canLoad").GetBoolean()).IsTrue();
			await Assert.That(body.GetProperty("files").GetArrayLength()).IsEqualTo(2).Because("the blank OBB field is ignored");
			await Assert.That(string.Join('|', body.GetProperty("loadOrder").EnumerateArray().Select(path => path.GetString()))).IsEqualTo($"{ApkPath}|{MainPath}");

			await Assert.That(apk.GetProperty("kind").GetString()).IsEqualTo("apk");
			await Assert.That(apk.GetProperty("fileName").GetString()).IsEqualTo("game.apk");
			await Assert.That(apk.GetProperty("role").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(apk.GetProperty("status").GetString()).IsEqualTo("warning");
			await Assert.That(apkMessage.GetProperty("severity").GetString()).IsEqualTo("warning");
			await Assert.That(apkMessage.GetProperty("code").GetString()).IsEqualTo(nameof(AndroidImportIssueCode.ManifestMissing));
			await Assert.That(apkMessage.GetProperty("text").GetString()).IsEqualTo(Localization.AndroidImportIssueManifestMissing);

			await Assert.That(main.GetProperty("kind").GetString()).IsEqualTo("obb");
			await Assert.That(main.GetProperty("role").GetString()).IsEqualTo("main");
			await Assert.That(main.GetProperty("packageName").GetString()).IsEqualTo("com.example.game");
			await Assert.That(main.GetProperty("versionCode").GetInt32()).IsEqualTo(5);
			await Assert.That(main.GetProperty("followsNamingConvention").GetBoolean()).IsTrue();
			await Assert.That(main.GetProperty("status").GetString()).IsEqualTo("ok");
			await Assert.That(main.GetProperty("messages").GetArrayLength()).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ValidateReportsErrorsAndAnEmptyLoadOrder()
	{
		(_, _, JsonElement body) = await PostValidate(Form(ApkPath, "/files/patch.5.com.example.game.obb"), CreateFiles());

		JsonElement patch = body.GetProperty("files")[1];
		using (Assert.Multiple())
		{
			await Assert.That(body.GetProperty("canLoad").GetBoolean()).IsFalse();
			await Assert.That(body.GetProperty("loadOrder").GetArrayLength()).IsEqualTo(0);
			await Assert.That(patch.GetProperty("status").GetString()).IsEqualTo("error");
			await Assert.That(patch.GetProperty("messages")[0].GetProperty("code").GetString()).IsEqualTo(nameof(AndroidImportIssueCode.FileNotFound));
			await Assert.That(patch.GetProperty("messages")[0].GetProperty("severity").GetString()).IsEqualTo("error");
		}
	}

	[Test]
	public async Task ValidateWithoutAFormAsksForAnApk()
	{
		(_, _, JsonElement body) = await PostValidate(string.Empty, CreateFiles());

		using (Assert.Multiple())
		{
			await Assert.That(body.GetProperty("canLoad").GetBoolean()).IsFalse();
			await Assert.That(body.GetProperty("files")[0].GetProperty("messages")[0].GetProperty("code").GetString()).IsEqualTo(nameof(AndroidImportIssueCode.ApkNotSpecified));
		}
	}

	[Test]
	public async Task EveryIssueCodeHasItsOwnMessage()
	{
		HashSet<string> messages = new(StringComparer.Ordinal);
		foreach (AndroidImportIssueCode code in Enum.GetValues<AndroidImportIssueCode>())
		{
			string message = AndroidImportReportFactory.GetMessage(new AndroidImportIssue(code, AndroidImportSeverity.Error, ["first", "second"]));
			await Assert.That(message).DoesNotContain("{0}").Because(code.ToString());
			await Assert.That(message).IsNotEqualTo(code.ToString());
			messages.Add(message);
		}
		await Assert.That(messages).Count().IsEqualTo(Enum.GetValues<AndroidImportIssueCode>().Length);
	}

	[Test]
	public async Task MessagesIncludeTheirArguments()
	{
		string message = AndroidImportReportFactory.GetMessage(new AndroidImportIssue(AndroidImportIssueCode.PackageMismatch, AndroidImportSeverity.Error, ["com.other.game", "com.example.game"]));
		using (Assert.Multiple())
		{
			await Assert.That(message).Contains("com.other.game");
			await Assert.That(message).Contains("com.example.game");
		}
	}

	[Test]
	public async Task CommandsPageKeepsTheLoadControlsAndAddsTheAndroidSection()
	{
		StringWriter writer = new();
		CommandsPage.Instance.WriteInnerContent(writer);
		string html = writer.ToString();

		using (Assert.Multiple())
		{
			// The existing controls are still there, unchanged.
			await Assert.That(html).Contains("action=\"/LoadFolder\"");
			await Assert.That(html).Contains("v-model=\"load_path\"");
			// The new section posts to its own endpoint with the APK and OBB fields.
			await Assert.That(html).Contains($"id=\"{AndroidImportSection.ElementId}\"");
			await Assert.That(html).Contains($"action=\"{AndroidImportApi.LoadUrl}\"");
			await Assert.That(html).Contains($"name=\"{AndroidImportApi.ApkField}\"");
			await Assert.That(html).Contains($"name=\"{AndroidImportApi.ObbField}\"");
			await Assert.That(html).Contains(Localization.AndroidImportTitle);
			await Assert.That(html.IndexOf("/LoadFolder", StringComparison.Ordinal)).IsLessThan(html.IndexOf(AndroidImportApi.LoadUrl, StringComparison.Ordinal));
		}
	}

	[Test]
	public async Task SectionScriptLoadsBeforeTheCommandsPageScript()
	{
		StringWriter writer = new();
		CommandsPage.Instance.Write(writer);
		string html = writer.ToString();

		int section = html.IndexOf(AndroidImportApi.ScriptUrl, StringComparison.Ordinal);
		int commands = html.IndexOf("/js/commands_page.js", StringComparison.Ordinal);
		using (Assert.Multiple())
		{
			await Assert.That(section).IsGreaterThanOrEqualTo(0);
			await Assert.That(section).IsLessThan(commands);
		}
	}

	[Test]
	public async Task ScriptsAreEmbeddedAndConnected()
	{
		string section = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded(AndroidImportApi.ScriptUrl));
		string commands = Encoding.UTF8.GetString(await StaticContentLoader.LoadEmbedded("/js/commands_page.js"));

		using (Assert.Multiple())
		{
			await Assert.That(section).Contains("const androidImportMixin");
			await Assert.That(section).Contains(AndroidImportApi.ValidateUrl);
			await Assert.That(commands).Contains("mixins: typeof androidImportMixin === 'undefined' ? [] : [androidImportMixin]");
		}
	}
}
