using System.Net;
using System.Net.Http;
using System.Text;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

/// <summary>
/// An <see cref="HttpMessageHandler"/> that answers from a delegate and records what it was asked, so no test touches the network.
/// </summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
	private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond;
	private int callCount;

	public FakeHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
	{
		this.respond = respond;
	}

	/// <summary>
	/// The number of requests received.
	/// </summary>
	public int CallCount => Volatile.Read(ref callCount);

	/// <summary>
	/// Whether the handler was disposed.
	/// </summary>
	public bool IsDisposed { get; private set; }

	/// <summary>
	/// The method of the last request.
	/// </summary>
	public HttpMethod? LastMethod { get; private set; }

	/// <summary>
	/// The address of the last request.
	/// </summary>
	public Uri? LastUri { get; private set; }

	/// <summary>
	/// Every header of the last request, by name, with the values joined as they would be sent.
	/// </summary>
	public Dictionary<string, string> LastHeaders { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// Whether the last request had a body.
	/// </summary>
	public bool LastHadContent { get; private set; }

	/// <summary>
	/// Answers every request with <paramref name="body"/> and <paramref name="status"/>.
	/// </summary>
	public static FakeHttpMessageHandler Answering(string body, HttpStatusCode status = HttpStatusCode.OK)
	{
		return new((_, _) =>
		{
			HttpResponseMessage response = new(status);
			response.Content = new StringContent(body, Encoding.UTF8, "application/json");
			return Task.FromResult(response);
		});
	}

	/// <summary>
	/// Fails every request with <paramref name="exception"/>.
	/// </summary>
	public static FakeHttpMessageHandler Throwing(Exception exception)
	{
		return new((_, _) => Task.FromException<HttpResponseMessage>(exception));
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		Interlocked.Increment(ref callCount);
		LastMethod = request.Method;
		LastUri = request.RequestUri;
		Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
		{
			headers[header.Key] = string.Join(", ", header.Value);
		}
		LastHeaders = headers;
		LastHadContent = request.Content is not null;
		return respond(request, cancellationToken);
	}

	protected override void Dispose(bool disposing)
	{
		IsDisposed = true;
		base.Dispose(disposing);
	}
}
