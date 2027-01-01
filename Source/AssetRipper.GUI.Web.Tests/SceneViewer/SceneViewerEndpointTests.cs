using AssetRipper.Assets;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Paths;
using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// Parameters, status codes and headers of every address of the scene viewer.
/// </summary>
internal class SceneViewerEndpointTests
{
	private static string PathOf(ViewerTestGame game)
	{
		return ((ScenePath)game.SceneAssets.GetPath()).ToJson();
	}

	private static string PathOf(IUnityObjectBase asset)
	{
		return asset.GetPath().ToJson();
	}

	[Test]
	public async Task SceneIsDescribedWithTheTokenThatOpensIt()
	{
		ViewerTestGame game = new();
		game.AddToScene("Door", game.AddToScene("House"));

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteSceneAsync, ("Path", PathOf(game)));

		(int kind, byte[] header) = answer.ReadSections()[0];
		using JsonDocument json = JsonDocument.Parse(header);
		string token = json.RootElement.GetProperty("token").GetString()!;
		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(kind).IsEqualTo(1);
			await Assert.That(json.RootElement.GetProperty("name").GetString()).IsEqualTo("Level");
			await Assert.That(json.RootElement.GetProperty("counts").GetProperty("objects").GetInt32()).IsEqualTo(2);
			await Assert.That(game.Viewer.FindScene(token)).IsNotNull();
			await Assert.That(answer.Response.Headers.CacheControl.ToString()).Contains("no-store");
			await Assert.That(answer.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
		}
	}

	[Test]
	public async Task PrefabIsOpenedWithAnyOfItsObjects()
	{
		ViewerTestGame game = new();
		ITransform chair = game.AddPrefab("Chair");
		ITransform leg = game.AddPrefab("Leg", chair);

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteSceneAsync, ("Root", PathOf(leg.GameObject_C4P!)));

		using JsonDocument json = JsonDocument.Parse(answer.ReadSections()[0].Payload);
		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(json.RootElement.GetProperty("name").GetString()).IsEqualTo("Chair");
			await Assert.That(json.RootElement.GetProperty("prefab").GetBoolean()).IsTrue();
		}
	}

	[Test]
	public async Task ObjectsThatAreParentsOfEachOtherDoNotHang()
	{
		ViewerTestGame game = new();
		ITransform first = game.AddPrefab("First");
		ITransform second = game.AddPrefab("Second", first);
		first.Father_C4P = second;
		second.Children_C4P.Add(first);

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteSceneAsync, ("Root", PathOf(first.GameObject_C4P!)));

		await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
	}

	[Test]
	public async Task DetailsAreFoundByNumberObjectAndComponent()
	{
		ViewerTestGame game = new();
		ITransform door = game.AddToScene("Door", game.AddToScene("House"));
		ViewerScene scene = await game.Viewer.GetSceneAsync(game.Scene);

		foreach ((string Name, string Value) wanted in ((string, string)[])[("Index", "1"), ("Asset", PathOf(door.GameObject_C4P!)), ("Asset", PathOf(door))])
		{
			ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteObjectAsync, ("Path", PathOf(game)), ("Token", scene.Token), wanted);

			using JsonDocument json = JsonDocument.Parse(answer.Body);
			using (Assert.Multiple())
			{
				await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
				await Assert.That(json.RootElement.GetProperty("index").GetInt32()).IsEqualTo(1);
				await Assert.That(json.RootElement.GetProperty("name").GetString()).IsEqualTo("Door");
			}
		}
	}

	[Test]
	public async Task GeometryHasASectionForEachMeshAlsoWhenOneFails()
	{
		ViewerTestGame game = new();
		ViewerScene scene = await game.OpenAsync([new BrokenGeometry(0), new BrokenGeometry(1), new BrokenGeometry(2)], [[0], [2, 1]], []);

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteGeometryAsync, ("Token", scene.Token), ("Chunk", "1"));

		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(answer.Response.ContentType).IsEqualTo("application/octet-stream");
			await Assert.That(GetIds(answer)).IsEqualTo("21:2 21:1").Because("both are a problem, and not an error of the request");
		}
	}

	[Test]
	public async Task TexturesHaveASectionForEachNumber()
	{
		ViewerTestGame game = new();
		ViewerTexture[] textures = [.. Enumerable.Range(0, 3).Select(_ => new ViewerTexture(game.Assets.CreateTexture2D(), 0, false))];
		ViewerScene scene = await game.OpenAsync([], [], textures);

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, SceneViewerEndpoints.WriteTexturesAsync, ("Token", scene.Token), ("Ids", "2,0"), ("Size", "64"), ("Formats", "s3tc,rgtc,bptc"));

		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(GetIds(answer)).IsEqualTo("31:2 31:0").Because("textures without data are a problem, and not an error of the request");
		}
	}

	public static IEnumerable<Func<(string Address, (string, string)[] Parameters, int Status)>> GetWrongRequests()
	{
		yield return () => ("View", [], 400);
		yield return () => ("View", [("Path", "nonsense")], 400);
		yield return () => ("View", [("Path", "{scene}"), ("Select", "nonsense")], 400);
		yield return () => ("View", [("Root", "")], 400);
		yield return () => ("Scene", [], 400);
		yield return () => ("Geometry", [("Chunk", "0")], 400);
		yield return () => ("Geometry", [("Token", "{token}")], 400);
		yield return () => ("Geometry", [("Token", "{token}"), ("Chunk", "-1")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Size", "64")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0,x"), ("Size", "64")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", string.Join(',', Enumerable.Repeat("0", 65))), ("Size", "64")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0"), ("Size", "100")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0"), ("Size", "8")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0"), ("Size", "32768")], 400);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0"), ("Size", "64"), ("Formats", "etc")], 400);
		yield return () => ("Object", [("Token", "{token}")], 400);
		yield return () => ("Object", [("Token", "{token}"), ("Index", "99999999999")], 400);
		yield return () => ("Object", [("Token", "{token}"), ("Asset", "nonsense")], 400);
		yield return () => ("Script", [], 400);
		yield return () => ("Script", [("Path", "nonsense")], 400);
		yield return () => ("Model", [("Token", "{token}"), ("Index", "0"), ("Whole", "2")], 400);

		yield return () => ("View", [("Path", "{noscene}")], 404);
		yield return () => ("View", [("Root", "{script}")], 404);
		yield return () => ("Scene", [("Path", "{noscene}")], 404);
		yield return () => ("Scene", [("Root", "{nothing}")], 404);
		yield return () => ("Geometry", [("Token", "{token}"), ("Chunk", "1")], 404);
		yield return () => ("Textures", [("Token", "{token}"), ("Ids", "0,1"), ("Size", "64")], 404);
		yield return () => ("Object", [("Token", "{token}"), ("Index", "1")], 404);
		yield return () => ("Object", [("Token", "{token}"), ("Asset", "{prefab}")], 404);
		yield return () => ("Script", [("Path", "{nothing}")], 404);
		yield return () => ("Script", [("Path", "{prefab}")], 404);
		yield return () => ("Model", [("Token", "{token}"), ("Index", "1")], 404);

		yield return () => ("Geometry", [("Token", "0123456789abcdef"), ("Chunk", "0")], 410);
		yield return () => ("Textures", [("Token", "0123456789abcdef"), ("Ids", "0"), ("Size", "64")], 410);
		yield return () => ("Object", [("Token", "0123456789abcdef"), ("Index", "0")], 410);
		yield return () => ("Model", [("Token", "0123456789abcdef"), ("Index", "0")], 410);
	}

	[Test]
	[MethodDataSource(nameof(GetWrongRequests))]
	public async Task WrongRequestIsAStatusAndASentence(string address, (string Name, string Value)[] parameters, int status)
	{
		ViewerTestGame game = new();
		game.AddToScene("House");
		ITransform prefab = game.AddPrefab("Chair");
		IMonoScript script = game.Assets.CreateMonoScript();
		ViewerScene scene = await game.OpenAsync([new BrokenGeometry(0)], [[0]], [new ViewerTexture(game.Assets.CreateTexture2D(), 0, false)]);
		(string, string)[] filled = [.. parameters.Select(parameter => (parameter.Name, parameter.Value
			.Replace("{scene}", PathOf(game), StringComparison.Ordinal)
			.Replace("{noscene}", ((ScenePath)game.Assets.GetPath()).ToJson(), StringComparison.Ordinal)
			.Replace("{prefab}", PathOf(prefab.GameObject_C4P!), StringComparison.Ordinal)
			.Replace("{script}", PathOf(script), StringComparison.Ordinal)
			.Replace("{nothing}", (script.GetPath() with { PathID = 1234567 }).ToJson(), StringComparison.Ordinal)
			.Replace("{token}", scene.Token, StringComparison.Ordinal)))];

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, GetHandler(address), filled);

		await AssertIsSentence(answer, status);
	}

	[Test]
	[Arguments("List")]
	[Arguments("View")]
	[Arguments("Scene")]
	[Arguments("Geometry")]
	[Arguments("Textures")]
	[Arguments("Object")]
	[Arguments("Script")]
	[Arguments("Model")]
	public async Task NothingIsThereWithoutAGame(string address)
	{
		await AssertIsSentence(await ViewerAnswer.AskAsync(null, GetHandler(address), ("Token", "x")), StatusCodes.Status404NotFound);
	}

	[Test]
	public async Task TokenIsGoneAfterASecondGame()
	{
		ViewerTestGame first = new();
		first.AddToScene("House");
		ViewerTestGame second = new();
		second.AddToScene("House");
		ViewerScene scene = await first.Viewer.GetSceneAsync(first.Scene);
		await second.Viewer.GetSceneAsync(second.Scene);
		(string, string)[] parameters = [("Path", PathOf(first)), ("Token", scene.Token), ("Index", "0")];

		ViewerAnswer before = await ViewerAnswer.AskAsync(first.GameData, SceneViewerEndpoints.WriteObjectAsync, parameters);
		ViewerAnswer after = await ViewerAnswer.AskAsync(second.GameData, SceneViewerEndpoints.WriteObjectAsync, parameters);

		await Assert.That(before.StatusCode).IsEqualTo(StatusCodes.Status200OK);
		await AssertIsSentence(after, StatusCodes.Status410Gone);
	}

	[Test]
	[Arguments(ScriptSourceState.Found, 200)]
	[Arguments(ScriptSourceState.Busy, 409)]
	[Arguments(ScriptSourceState.Failed, 500)]
	public async Task CodeIsPlainTextInEveryCase(ScriptSourceState state, int status)
	{
		ViewerTestGame game = new();

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, (context, _, _) => SceneViewerEndpoints.WriteScriptAsync(context, new(state, "class <Größe>")));

		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(status);
			await Assert.That(answer.Text).IsEqualTo("class <Größe>");
			await Assert.That(answer.Response.ContentType).IsEqualTo("text/plain; charset=utf-8");
		}
	}

	[Test]
	public async Task ExceptionIsAnAnswerAndNotARedirect()
	{
		ViewerTestGame game = new();

		ViewerAnswer answer = await ViewerAnswer.AskAsync(game.GameData, static (context, _, _) =>
		{
			context.Response.Headers.ContentDisposition = "attachment";
			context.Response.ContentLength = 5;
			throw new InvalidOperationException("secret detail");
		});

		await AssertIsSentence(answer, StatusCodes.Status500InternalServerError);
		using (Assert.Multiple())
		{
			await Assert.That(answer.Text).DoesNotContain("secret detail");
			await Assert.That(answer.Response.Headers.Location.Count).IsEqualTo(0);
			await Assert.That(answer.Response.Headers.ContentDisposition.Count).IsEqualTo(0);
			await Assert.That(answer.Response.ContentLength).IsNull();
		}
	}

	[Test]
	public async Task HalfAnswerIsCutOff()
	{
		ViewerTestGame game = new();
		DefaultHttpContext context = new();
		Lifetime lifetime = new();
		context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
		context.Features.Set<IHttpResponseFeature>(new StartedResponse());

		await SceneViewerEndpoints.AnswerAsync(context, game.GameData, static (_, _, _) => throw new InvalidOperationException());

		await Assert.That(lifetime.IsAborted).IsTrue();
	}

	[Test]
	public async Task EveryAddressIsThere()
	{
		await using WebApplication app = WebApplication.CreateSlimBuilder().Build();

		SceneViewerEndpoints.Map(app);

		string[] routes = [.. ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText!)];
		string[] expected =
		[
			"/SceneViewer", "/SceneViewer/View", "/SceneViewer/Scene.bin", "/SceneViewer/Geometry.bin", "/SceneViewer/Textures.bin",
			"/SceneViewer/Object.json", "/SceneViewer/Script.cs", "/SceneViewer/Model.glb", "/css/scene_viewer.css",
			"/js/scene_viewer_camera.js", "/js/scene_viewer_code.js", "/js/scene_viewer_format.js", "/js/scene_viewer_loader.js", "/js/scene_viewer_main.js",
			"/js/scene_viewer_math.js", "/js/scene_viewer_panel.js", "/js/scene_viewer_renderer.js", "/js/scene_viewer_state.js", "/js/scene_viewer_tree.js",
		];
		await Assert.That(expected.Except(routes, StringComparer.Ordinal)).IsEmpty();
	}

	private static SceneViewerEndpoints.Handler GetHandler(string address)
	{
		return address switch
		{
			"List" => SceneViewerEndpoints.WriteListAsync,
			"View" => SceneViewerEndpoints.WriteViewAsync,
			"Scene" => SceneViewerEndpoints.WriteSceneAsync,
			"Geometry" => SceneViewerEndpoints.WriteGeometryAsync,
			"Textures" => SceneViewerEndpoints.WriteTexturesAsync,
			"Object" => SceneViewerEndpoints.WriteObjectAsync,
			"Script" => SceneViewerEndpoints.WriteScriptAsync,
			"Model" => SceneViewerEndpoints.WriteModelAsync,
			_ => throw new ArgumentOutOfRangeException(nameof(address)),
		};
	}

	private static async Task AssertIsSentence(ViewerAnswer answer, int status)
	{
		using (Assert.Multiple())
		{
			await Assert.That(answer.StatusCode).IsEqualTo(status).Because(answer.Text);
			await Assert.That(answer.Response.ContentType).IsEqualTo("text/plain; charset=utf-8");
			await Assert.That(answer.Text).EndsWith(".");
			await Assert.That(answer.Text).DoesNotContain("\n").Because("nobody can read a stack trace");
			await Assert.That(answer.Response.Headers.CacheControl.ToString()).Contains("no-store");
			await Assert.That(answer.Response.Headers.XContentTypeOptions.ToString()).IsEqualTo("nosniff");
		}
	}

	private static string GetIds(ViewerAnswer answer)
	{
		return string.Join(' ', answer.ReadSections().Select(section => $"{section.Kind}:{BinaryPrimitives.ReadInt32LittleEndian(section.Payload)}"));
	}

	private sealed record class BrokenGeometry(int Number) : GeometrySource
	{
		public override string Name => "Broken";
		public override long EstimatedSize => 0;
		public override (Vector3 Center, Vector3 Extent) EstimatedBounds => default;
		public override bool TryRead(out MeshData data)
		{
			throw new InvalidDataException("This mesh is broken.");
		}
	}

	private sealed class StartedResponse : HttpResponseFeature
	{
		public override bool HasStarted => true;
	}

	private sealed class Lifetime : IHttpRequestLifetimeFeature
	{
		public CancellationToken RequestAborted { get; set; }
		public bool IsAborted { get; private set; }
		public void Abort()
		{
			IsAborted = true;
		}
	}
}
