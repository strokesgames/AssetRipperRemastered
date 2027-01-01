using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.Documentation;
using AssetRipper.Import.Logging;
using AssetRipper.Processing;
using AssetRipper.Web.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using System.Buffers;
using System.IO.Pipelines;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The addresses of the scene viewer. None of them changes the game.
/// </summary>
/// <remarks>
/// Every answer that is not a success is one plain sentence: 400 for a wrong parameter, 404 when there is no such thing,
/// 409 when the code has to wait for an export, 410 when the browser shows a scene that is not kept anymore, 500 for the rest.
/// The error handling of the program would answer with the home page, which a script cannot use, so nothing gets that far.
/// </remarks>
internal static class SceneViewerEndpoints
{
	internal static class Urls
	{
		public const string List = "/SceneViewer";
		public const string View = List + "/View";
		public const string Scene = List + "/Scene.bin";
		public const string Geometry = List + "/Geometry.bin";
		public const string Textures = List + "/Textures.bin";
		public const string Object = List + "/Object.json";
		public const string Script = List + "/Script.cs";
		public const string Model = List + "/Model.glb";
	}

	/// <summary>
	/// The header with something to know about a saved model, percent encoded because headers are ASCII.
	/// </summary>
	public const string NoteHeader = "X-Viewer-Note";

	private const string BinaryType = "application/octet-stream";
	private const string JsonType = "application/json";
	private const string TextType = "text/plain; charset=utf-8";
	private const string ModelType = "model/gltf-binary";

	/// <summary>
	/// The files of the page: every script with this prefix in its name, so a new one needs no change here.
	/// </summary>
	private const string ScriptResourcePrefix = "AssetRipper.GUI.Web.StaticContent.js.scene_viewer_";
	private const string ScriptUrlPrefix = "/js/scene_viewer_";

	/// <summary>
	/// Answers one request about a loaded game.
	/// </summary>
	internal delegate Task Handler(HttpContext context, ViewerGame game, SceneViewerRequest request);

	/// <summary>
	/// The addresses of all scripts of the page.
	/// </summary>
	internal static IEnumerable<string> ScriptUrls => typeof(SceneViewerEndpoints).Assembly.GetManifestResourceNames()
		.Where(static name => name.StartsWith(ScriptResourcePrefix, StringComparison.Ordinal))
		.Select(static name => string.Concat(ScriptUrlPrefix, name.AsSpan(ScriptResourcePrefix.Length)));

	/// <summary>
	/// Maps the pages, the answers for the browser and the files.
	/// </summary>
	/// <param name="endpoints">The application.</param>
	public static void Map(IEndpointRouteBuilder endpoints)
	{
		foreach (string url in ScriptUrls)
		{
			endpoints.MapStaticFile(url, "text/javascript");
		}
		endpoints.MapStaticFile(SceneViewerPage.StyleUrl, "text/css");

		endpoints.MapHandler(Urls.List, WriteListAsync)
			.WithSummary("The scenes and prefabs of the loaded game, with links into the scene viewer.")
			.ProducesHtmlPage();
		endpoints.MapHandler(Urls.View, WriteViewAsync)
			.WithSummary("Walk through a scene or prefab.")
			.ProducesHtmlPage()
			.WithPlaceParameters()
			.WithQueryStringParameter(SceneViewerRequest.SelectParameter, "The path of an asset to select.");
		endpoints.MapHandler(Urls.Scene, Gated(WriteSceneAsync))
			.WithSummary("Get the description of a scene for the scene viewer.")
			.Produces<byte[]>(contentType: BinaryType)
			.WithPlaceParameters();
		endpoints.MapHandler(Urls.Geometry, Gated(WriteGeometryAsync))
			.WithSummary("Get some meshes of an open scene.")
			.Produces<byte[]>(contentType: BinaryType)
			.WithOpenSceneParameters()
			.WithQueryStringParameter(SceneViewerRequest.ChunkParameter, "The number of the chunk.", true);
		endpoints.MapHandler(Urls.Textures, Gated(WriteTexturesAsync))
			.WithSummary("Get some textures of an open scene.")
			.Produces<byte[]>(contentType: BinaryType)
			.WithOpenSceneParameters()
			.WithQueryStringParameter(SceneViewerRequest.IdsParameter, $"At most {SceneViewerRequest.MaxTextures} numbers of textures, with commas.", true)
			.WithQueryStringParameter(SceneViewerRequest.SizeParameter, "The most pixels of the longer side, a power of two.", true)
			.WithQueryStringParameter(SceneViewerRequest.FormatsParameter, "The compressed formats that the browser can read: s3tc, rgtc, bptc.");
		endpoints.MapHandler(Urls.Object, Gated(WriteObjectAsync))
			.WithSummary("Get the components, fields and materials of an object in an open scene.")
			.Produces<string>(contentType: JsonType)
			.WithOpenSceneParameters()
			.WithQueryStringParameter(SceneViewerRequest.IndexParameter, "The number of the object.")
			.WithQueryStringParameter(SceneViewerRequest.AssetParameter, "The path of the object or one of its components, in place of the number.");
		endpoints.MapHandler(Urls.Script, WriteScriptAsync)
			.WithSummary("Get the C# code of a script.")
			.Produces<string>(contentType: "text/plain")
			.WithQueryStringParameter(SceneViewerRequest.PathParameter, "The path of the script.", true);
		endpoints.MapHandler(Urls.Model, Gated(WriteModelAsync))
			.WithSummary("Save an object of an open scene as a GLB file.")
			.Produces<byte[]>(contentType: ModelType)
			.WithOpenSceneParameters()
			.WithQueryStringParameter(SceneViewerRequest.IndexParameter, "The number of the object.", true)
			.WithQueryStringParameter(SceneViewerRequest.WholeParameter, "1 for the object at the top with skeletons and animations.");
	}

	/// <summary>
	/// Answers a request, and turns everything that goes wrong into a status and a sentence.
	/// </summary>
	/// <param name="context">The request.</param>
	/// <param name="gameData">The loaded game, or null.</param>
	/// <param name="handler">Writes the answer.</param>
	internal static async Task AnswerAsync(HttpContext context, GameData? gameData, Handler handler)
	{
		SetCommonHeaders(context.Response);
		try
		{
			ViewerGame game = gameData is null
				? throw new ViewerRequestException(StatusCodes.Status404NotFound, "No game is loaded.")
				: ViewerGame.Get(gameData);
			await handler(context, game, new SceneViewerRequest(context.Request.Query, game));
		}
		catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
		{
			// Nobody waits for this answer anymore.
		}
		catch (Exception ex) when (context.Response.HasStarted)
		{
			// The browser has to see a broken answer, and not a short one that looks complete.
			Logger.Error(LogCategory.General, $"The scene viewer could not finish the answer to {context.Request.Path}", ex);
			context.Abort();
		}
		catch (ViewerRequestException ex)
		{
			await WriteSentenceAsync(context, ex.StatusCode, ex.Message);
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.General, $"The scene viewer could not answer {context.Request.Path}", ex);
			await WriteSentenceAsync(context, StatusCodes.Status500InternalServerError, "The program could not do this. Its log has the details.");
		}
	}

	/// <summary>
	/// Makes a handler wait at <see cref="ViewerGate.Shared"/>.
	/// </summary>
	private static Handler Gated(Handler handler)
	{
		return async (context, game, request) =>
		{
			using IDisposable place = await ViewerGate.Shared.EnterAsync(context.RequestAborted);
			await handler(context, game, request);
		};
	}

	internal static Task WriteListAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		return new SceneListPage(game).WriteToResponse(context.Response);
	}

	internal static Task WriteViewAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		SceneViewerRequest.Place place = request.GetPlace();
		SceneViewerPage page = new(place.Name, place.Query, request.GetSelect());
		context.Response.Headers.ContentSecurityPolicy = SceneViewerPage.SecurityPolicy;
		return page.WriteToResponse(context.Response);
	}

	internal static async Task WriteSceneAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		// The scene is finished even when this browser goes away, because others can wait for the same one.
		ViewerScene scene = await request.GetSceneAsync().WaitAsync(context.RequestAborted);
		await WriteBytesAsync(context, BinaryType, scene.Description);
	}

	internal static Task WriteGeometryAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		ViewerScene scene = request.GetOpenScene();
		IReadOnlyList<int> meshes = request.GetChunk(scene);
		return WriteSectionsAsync(context, meshes, (id, output) => GeometryWriter.Write(id, scene.Meshes[id], output));
	}

	internal static Task WriteTexturesAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		ViewerScene scene = request.GetOpenScene();
		int[] textures = request.GetTextures(scene);
		int size = request.GetSize();
		BlockFormats formats = request.GetFormats();
		return WriteSectionsAsync(context, textures, (id, output) => TextureReader.Write(id, scene.Textures[id], size, formats, output));
	}

	internal static Task WriteObjectAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		ViewerScene scene = request.GetOpenScene();
		int index = request.GetObject(scene);
		ArrayBufferWriter<byte> output = new();
		using (Utf8JsonWriter writer = new(output))
		{
			ObjectDetailsWriter.Write(writer, scene, index, game.AssemblyManager);
		}
		return WriteBytesAsync(context, JsonType, output.WrittenMemory);
	}

	internal static Task WriteScriptAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		return WriteScriptAsync(context, game.ScriptSource.Get(request.GetScript()));
	}

	internal static Task WriteScriptAsync(HttpContext context, ScriptSourceResult result)
	{
		return WriteSentenceAsync(context, result.State switch
		{
			ScriptSourceState.Found => StatusCodes.Status200OK,
			ScriptSourceState.Busy => StatusCodes.Status409Conflict,
			_ => StatusCodes.Status500InternalServerError,
		}, result.Text);
	}

	internal static async Task WriteModelAsync(HttpContext context, ViewerGame game, SceneViewerRequest request)
	{
		ViewerScene scene = request.GetOpenScene();
		int index = request.GetObject(scene);
		bool whole = request.GetWhole();

		// The writer of the file cannot wait for a slow browser, and the file can be larger than the memory should be.
		string path = Path.Join(Path.GetTempPath(), $"AssetRipper_{Guid.NewGuid():N}.glb");
		await using FileStream file = new(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
		if (!ObjectModel.TryWrite(scene, index, whole, file, out string? note, out string? error))
		{
			throw new ViewerRequestException(StatusCodes.Status500InternalServerError, error);
		}

		string name = scene.Objects[whole ? scene.GetRoot(index) : index].Name;
		ContentDispositionHeaderValue disposition = new("attachment");
		disposition.SetHttpFileName(ObjectModel.GetFileName(name));
		context.Response.Headers.ContentDisposition = disposition.ToString();
		if (note is not null)
		{
			context.Response.Headers[NoteHeader] = Uri.EscapeDataString(note);
		}
		context.Response.ContentType = ModelType;
		context.Response.ContentLength = file.Length;
		file.Position = 0;
		await file.CopyToAsync(context.Response.Body, context.RequestAborted);
	}

	/// <summary>
	/// Writes one section after the other to the browser, so that only one is in memory.
	/// </summary>
	private static async Task WriteSectionsAsync(HttpContext context, IReadOnlyList<int> ids, Action<int, IBufferWriter<byte>> write)
	{
		context.Response.ContentType = BinaryType;
		await context.Response.StartAsync(context.RequestAborted);
		PipeWriter output = context.Response.BodyWriter;
		ViewerFormat.WriteStart(output);
		foreach (int id in ids)
		{
			write(id, output);
			FlushResult result = await output.FlushAsync(context.RequestAborted);
			if (result.IsCompleted)
			{
				return;
			}
		}
		await output.FlushAsync(context.RequestAborted);
	}

	private static async Task WriteBytesAsync(HttpContext context, string contentType, ReadOnlyMemory<byte> data)
	{
		context.Response.ContentType = contentType;
		context.Response.ContentLength = data.Length;
		await context.Response.Body.WriteAsync(data, context.RequestAborted);
	}

	private static Task WriteSentenceAsync(HttpContext context, int statusCode, string text)
	{
		context.Response.Clear();
		SetCommonHeaders(context.Response);
		context.Response.StatusCode = statusCode;
		context.Response.ContentType = TextType;
		return context.Response.WriteAsync(text, context.RequestAborted);
	}

	private static void SetCommonHeaders(HttpResponse response)
	{
		response.DisableCaching();
		response.Headers.XContentTypeOptions = "nosniff";
	}

	private static RouteHandlerBuilder MapHandler(this IEndpointRouteBuilder endpoints, [StringSyntax("Route")] string url, Handler handler)
	{
		return endpoints.MapGet(url, context => AnswerAsync(context, GameFileLoader.Current, handler));
	}

	private static RouteHandlerBuilder WithPlaceParameters(this RouteHandlerBuilder builder)
	{
		return builder
			.WithQueryStringParameter(SceneViewerRequest.PathParameter, "The path of a scene.")
			.WithQueryStringParameter(SceneViewerRequest.RootParameter, "The path of an object of a prefab, when there is no scene.");
	}

	private static RouteHandlerBuilder WithOpenSceneParameters(this RouteHandlerBuilder builder)
	{
		return builder
			.WithPlaceParameters()
			.WithQueryStringParameter(SceneViewerRequest.TokenParameter, "The token in the description of the scene.", true);
	}
}
