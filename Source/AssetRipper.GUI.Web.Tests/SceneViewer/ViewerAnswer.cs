using AssetRipper.GUI.Web.SceneViewer;
using AssetRipper.Processing;
using Microsoft.AspNetCore.Http;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// The answer to one request of the scene viewer.
/// </summary>
/// <param name="Response">The status and the headers.</param>
/// <param name="Body">The body.</param>
internal sealed record ViewerAnswer(HttpResponse Response, byte[] Body)
{
	public int StatusCode => Response.StatusCode;

	public string Text => Encoding.UTF8.GetString(Body);

	/// <summary>
	/// Asks without a server.
	/// </summary>
	/// <param name="gameData">The loaded game, or null.</param>
	/// <param name="handler">One of the methods in <see cref="SceneViewerEndpoints"/>.</param>
	/// <param name="parameters">The parameters, not encoded.</param>
	public static async Task<ViewerAnswer> AskAsync(GameData? gameData, SceneViewerEndpoints.Handler handler, params (string Name, string Value)[] parameters)
	{
		DefaultHttpContext context = new();
		MemoryStream body = new();
		context.Response.Body = body;
		context.Request.Method = "GET";
		context.Request.QueryString = QueryString.Create(parameters.Select(parameter => KeyValuePair.Create(parameter.Name, (string?)parameter.Value)));

		await SceneViewerEndpoints.AnswerAsync(context, gameData, handler);
		return new ViewerAnswer(context.Response, body.ToArray());
	}

	/// <summary>
	/// Reads the sections of a binary answer, as they are written in the design and not with the code of the program.
	/// </summary>
	public IReadOnlyList<(int Kind, byte[] Payload)> ReadSections()
	{
		if (!Body.AsSpan(0, 8).SequenceEqual("ARSV\u0001\0\0\0"u8))
		{
			throw new InvalidDataException("This is not an answer of the scene viewer.");
		}
		List<(int, byte[])> sections = [];
		for (int at = 8; at < Body.Length;)
		{
			int length = BinaryPrimitives.ReadInt32LittleEndian(Body.AsSpan(at + 4));
			sections.Add((BinaryPrimitives.ReadInt32LittleEndian(Body.AsSpan(at)), Body.AsSpan(at + 8, length).ToArray()));
			at += 8 + (length + 7) / 8 * 8;
		}
		return sections;
	}
}
