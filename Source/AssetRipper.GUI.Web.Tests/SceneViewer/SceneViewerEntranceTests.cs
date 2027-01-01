using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Pages.Assets;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Reflection;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// The ways from the rest of the program into the scene viewer.
/// </summary>
internal class SceneViewerEntranceTests
{
	[Test]
	public async Task ThePageOfAnObjectHasALink()
	{
		ViewerTestGame game = new();
		ITransform door = game.AddToScene("Door");

		using StringWriter inScene = new();
		new InformationTab(door.GameObject_C4P!, door.GameObject_C4P!.GetPath()).Write(inScene);
		using StringWriter elsewhere = new();
		new InformationTab(game.Assets.CreateMaterial(), default).Write(elsewhere);

		using (Assert.Multiple())
		{
			await Assert.That(inScene.ToString()).Contains(SceneViewerEndpoints.Urls.View);
			await Assert.That(elsewhere.ToString()).DoesNotContain(SceneViewerEndpoints.Urls.View);
		}
	}

	/// <remarks>
	/// This changes the loaded game of the whole program, so nothing else can run at the same time.
	/// </remarks>
	[Test]
	[NotInParallel]
	public async Task TheMenuHasTheViewerWhileAGameIsLoaded()
	{
		string without = GetPage();
		string with = "";
		await WithGameAsync(new ViewerTestGame().GameData, () =>
		{
			with = GetPage();
			return Task.CompletedTask;
		});

		using (Assert.Multiple())
		{
			await Assert.That(without).DoesNotContain($"href=\"{SceneViewerEndpoints.Urls.List}\"");
			await Assert.That(with).Contains($"href=\"{SceneViewerEndpoints.Urls.List}\"");
		}

		static string GetPage()
		{
			using StringWriter writer = new();
			new PageWithMenu().Write(writer);
			return writer.ToString();
		}
	}

	/// <summary>
	/// Each of these can need seconds and a lot of memory, so only a few work at the same time.
	/// </summary>
	[Test]
	[NotInParallel]
	public async Task LargeAnswersWaitAtTheGate()
	{
		ViewerTestGame game = new();
		game.AddToScene("Door");
		ViewerScene scene = await game.Viewer.GetSceneAsync(game.Scene);
		string scenePath = ((ScenePath)game.SceneAssets.GetPath()).ToJson();
		await using WebApplication app = WebApplication.CreateSlimBuilder().Build();
		SceneViewerEndpoints.Map(app);
		RouteEndpoint[] endpoints = [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()];

		await WithGameAsync(game.GameData, async () =>
		{
			List<IDisposable> places = [];
			for (int i = 0; i < 4; i++)
			{
				places.Add(await ViewerGate.Shared.EnterAsync(default));
			}

			Dictionary<string, Task> requests = [];
			foreach (string url in (string[])[SceneViewerEndpoints.Urls.List, SceneViewerEndpoints.Urls.Scene, SceneViewerEndpoints.Urls.Geometry, SceneViewerEndpoints.Urls.Textures, SceneViewerEndpoints.Urls.Object, SceneViewerEndpoints.Urls.Model])
			{
				DefaultHttpContext context = new();
				context.Response.Body = new MemoryStream();
				context.Request.QueryString = QueryString.Create((KeyValuePair<string, string?>[])[new("Path", scenePath), new("Token", scene.Token), new("Index", "0")]);
				requests.Add(url, endpoints.Single(endpoint => endpoint.RoutePattern.RawText == url).RequestDelegate!(context));
			}
			string[] waiting = [.. requests.Where(static request => !request.Value.IsCompleted).Select(static request => request.Key)];
			places.ForEach(static place => place.Dispose());
			await Task.WhenAll(requests.Values).WaitAsync(TimeSpan.FromSeconds(60));

			await Assert.That(string.Join(' ', waiting)).IsEqualTo("/SceneViewer/Scene.bin /SceneViewer/Geometry.bin /SceneViewer/Textures.bin /SceneViewer/Object.json /SceneViewer/Model.glb");
		});
	}

	/// <summary>
	/// A test cannot start the program, because that never ends. So this looks for the call in it.
	/// </summary>
	[Test]
	public async Task TheProgramHasTheAddressesOfTheViewer()
	{
		ModuleDefinition module = ModuleDefinition.FromFile(Path.Combine(AppContext.BaseDirectory, "AssetRipper.GUI.Web.dll"));
		TypeDefinition launcher = module.GetAllTypes().Single(type => type.FullName == typeof(WebApplicationLauncher).FullName);

		bool isCalled = launcher.Methods
			.Where(static method => method.CilMethodBody is not null)
			.SelectMany(static method => method.CilMethodBody!.Instructions)
			.Any(static instruction => instruction.OpCode.Code is CilCode.Call
				&& instruction.Operand is IMethodDescriptor { Name.Value: nameof(SceneViewerEndpoints.Map) } method
				&& method.DeclaringType?.FullName == typeof(SceneViewerEndpoints).FullName);

		await Assert.That(isCalled).IsTrue();
	}

	private static async Task WithGameAsync(GameData gameData, Func<Task> action)
	{
		PropertyInfo loaded = typeof(GameFileLoader).GetProperty("GameData", BindingFlags.Static | BindingFlags.NonPublic)!;
		loaded.SetValue(null, gameData);
		try
		{
			await action();
		}
		finally
		{
			loaded.SetValue(null, null);
		}
	}

	private sealed class PageWithMenu : DefaultPage
	{
		public override string GetTitle()
		{
			return "Page";
		}

		public override void WriteInnerContent(TextWriter writer)
		{
		}
	}
}
