using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.UnityProjects;
using AssetRipper.GUI.Localizations;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.GUI.Web.Pages;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Primitives;

namespace AssetRipper.GUI.Web.Tests;

internal class UnityPackageExportTests
{
	private const string PackageFileName = "ExportedProject.unitypackage";

	[Test]
	public async Task FormPostsTheExportFieldsToTheUnityPackageRoute()
	{
		string html = WriteForm();

		using (Assert.Multiple())
		{
			await Assert.That(html).Contains("action=\"/Export/UnityPackage\"");
			await Assert.That(html).Contains("method=\"post\"");
			await Assert.That(html).Contains("name=\"Path\"");
			await Assert.That(html).Contains("v-model=\"export_path\"");
			await Assert.That(html).Contains("name=\"CreateSubfolder\"");
			await Assert.That(html).Contains("v-model=\"create_subfolder\"");
		}
	}

	[Test]
	public async Task ButtonIsStyledLikeTheOtherExportButtonsButNeverAsDestructive()
	{
		string html = WriteForm();

		using (Assert.Multiple())
		{
			await Assert.That(Localization.ExportUnityPackage).IsEqualTo("Export Unity Package");
			await Assert.That(html).Contains(Localization.ExportUnityPackage);
			await Assert.That(html).Contains("btn btn-primary");
			await Assert.That(html).DoesNotContain("btn-danger").Because("the package export never clears the folder");
			await Assert.That(html).Contains("disabled").Because("the button is disabled while the path is empty");
		}
	}

	[Test]
	public async Task ReplacementQuestionIsLocalized()
	{
		await Assert.That(Localization.ExportUnityPackageReplaceUserConfirmation).Contains("Unity package");
	}

	[Test]
	public async Task RouteAcceptsPostRequests()
	{
		WebApplication app = WebApplication.CreateSlimBuilder().Build();
		try
		{
			UnityPackageCommands.MapRoutes(app);

			RouteEndpoint endpoint = ((IEndpointRouteBuilder)app).DataSources
				.SelectMany(source => source.Endpoints)
				.OfType<RouteEndpoint>()
				.Single(e => e.RoutePattern.RawText == UnityPackageCommands.ExportUrl);
			IReadOnlyList<string> methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
			await Assert.That(string.Join(',', methods)).IsEqualTo(HttpMethods.Post);
		}
		finally
		{
			await app.DisposeAsync();
		}
	}

	[Test]
	public async Task SubfolderHasTheSameNameAsForTheOtherExports()
	{
		DateTime time = new(2026, 12, 13, 1, 2, 3, DateTimeKind.Utc);
		using (Assert.Multiple())
		{
			await Assert.That(UnityPackageCommands.GetDestinationDirectory("out", true, time)).IsEqualTo(Path.Combine("out", "AssetRipper_export_20261213_010203"));
			await Assert.That(UnityPackageCommands.GetDestinationDirectory("out", false, time)).IsEqualTo("out");
		}
	}

	[Test]
	public async Task RequestWithoutAPathReturnsToTheCommandsPage()
	{
		HttpContext context = CreateFormContext([]);

		await Commands.HandleCommand<UnityPackageCommands.ExportUnityPackage>(context);

		await Assert.That(context.Response.Headers.Location.ToString()).IsEqualTo("/Commands");
	}

	[Test]
	public async Task RequestWithoutALoadedGameWritesNothing()
	{
		string directory = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(RequestWithoutALoadedGameWritesNothing)}_{Guid.NewGuid():N}");
		HttpContext context = CreateFormContext([new("Path", directory), new("CreateSubfolder", "false")]);

		await Commands.HandleCommand<UnityPackageCommands.ExportUnityPackage>(context);

		using (Assert.Multiple())
		{
			await Assert.That(GameFileLoader.IsLoaded).IsFalse();
			await Assert.That(context.Response.Headers.Location.ToString()).IsEqualTo("/");
			await Assert.That(Directory.Exists(directory)).IsFalse();
		}
	}

	[Test]
	public async Task NewPackageIsWrittenWithoutAskingForConfirmation()
	{
		string directory = CreateTemporaryDirectory(nameof(NewPackageIsWrittenWithoutAskingForConfirmation));
		try
		{
			int questions = 0;
			string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), directory, () =>
			{
				questions++;
				return Task.FromResult(false);
			});

			using (Assert.Multiple())
			{
				await Assert.That(packagePath).IsEqualTo(Path.Combine(directory, PackageFileName));
				await Assert.That(questions).IsEqualTo(0);
				await Assert.That(IsGzip(File.ReadAllBytes(packagePath!))).IsTrue();
				await Assert.That(ListEntries(directory)).IsEqualTo(packagePath).Because("nothing but the package is left in the folder");
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	[Test]
	public async Task DeclinedReplacementKeepsTheExistingPackage()
	{
		string directory = CreateTemporaryDirectory(nameof(DeclinedReplacementKeepsTheExistingPackage));
		try
		{
			string existing = Path.Combine(directory, PackageFileName);
			File.WriteAllText(existing, "old package");
			int questions = 0;

			string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), directory, () =>
			{
				questions++;
				return Task.FromResult(false);
			});

			using (Assert.Multiple())
			{
				await Assert.That(packagePath).IsNull();
				await Assert.That(questions).IsEqualTo(1);
				await Assert.That(File.ReadAllText(existing)).IsEqualTo("old package");
				await Assert.That(ListEntries(directory)).IsEqualTo(existing).Because("nothing but the old package is left in the folder");
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	[Test]
	public async Task ConfirmedReplacementWritesTheNewPackage()
	{
		string directory = CreateTemporaryDirectory(nameof(ConfirmedReplacementWritesTheNewPackage));
		try
		{
			string existing = Path.Combine(directory, PackageFileName);
			File.WriteAllText(existing, "old package");

			string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), directory, () => Task.FromResult(true));

			using (Assert.Multiple())
			{
				await Assert.That(packagePath).IsEqualTo(existing);
				await Assert.That(IsGzip(File.ReadAllBytes(existing))).IsTrue();
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	// This overload runs the export as the job that all pages share.
	[Test]
	[NotInParallel(nameof(ExportJobRunner.Shared))]
	public async Task HeadlessExportReplacesWithoutAsking()
	{
		string directory = CreateTemporaryDirectory(nameof(HeadlessExportReplacesWithoutAsking));
		try
		{
			string existing = Path.Combine(directory, PackageFileName);
			File.WriteAllText(existing, "old package");

			string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), directory, true);

			using (Assert.Multiple())
			{
				await Assert.That(packagePath).IsEqualTo(existing);
				await Assert.That(IsGzip(File.ReadAllBytes(existing))).IsTrue();
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	[Test]
	public async Task FolderNamedLikeThePackageStopsTheExport()
	{
		string directory = CreateTemporaryDirectory(nameof(FolderNamedLikeThePackageStopsTheExport));
		try
		{
			string blocking = Path.Combine(directory, PackageFileName);
			Directory.CreateDirectory(blocking);

			string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), directory, () => Task.FromResult(true));

			using (Assert.Multiple())
			{
				await Assert.That(packagePath).IsNull();
				await Assert.That(ListEntries(directory)).IsEqualTo(blocking).Because("no staging folder or temporary file is created");
			}
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	[Test]
	public async Task EmptyDestinationIsRejected()
	{
		string? packagePath = await UnityPackageExport.ExportAsync(CreateGameData(), new ExportHandler(new()), "", () => Task.FromResult(true));

		await Assert.That(packagePath).IsNull();
	}

	private static string WriteForm()
	{
		StringWriter writer = new();
		UnityPackageExportForm.Write(writer);
		return writer.ToString();
	}

	private static HttpContext CreateFormContext(KeyValuePair<string, StringValues>[] fields)
	{
		DefaultHttpContext context = new();
		context.Request.Method = HttpMethods.Post;
		context.Request.ContentType = "application/x-www-form-urlencoded";
		context.Request.Form = new FormCollection(new Dictionary<string, StringValues>(fields));
		return context;
	}

	private static GameData CreateGameData()
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(new UnityVersion(2022, 3));
		collection.CreateMonoBehaviour().Name = "Settings";
		return new((GameBundle)collection.Bundle, collection.Version, new BaseManager((s) => { }), null);
	}

	private static string CreateTemporaryDirectory(string name)
	{
		string path = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{name}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(path);
		return path;
	}

	private static string ListEntries(string directory)
	{
		return string.Join('\n', Directory.GetFileSystemEntries(directory).Order(StringComparer.Ordinal));
	}

	private static bool IsGzip(byte[] bytes)
	{
		return bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;
	}
}
