using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// Asks GitHub for the newest AssetRipperRemastered release and compares it with the running build.
/// </summary>
/// <remarks>
/// <para>
/// The check sends one anonymous GET request to <see cref="ReleasesApiUrl"/> with a User-Agent that holds only the product
/// name and version, and an Accept header. It sends no token, cookie or other data, so it does not use
/// <see cref="HttpClientBuilder"/>, whose User-Agent also describes the operating system and memory of the computer.
/// </para>
/// <para>
/// The list endpoint is used because <c>/releases/latest</c> ignores pre-releases, and the first releases are pre-releases.
/// <see cref="CheckAsync"/> never throws: every failure, including a timeout, becomes an <see cref="UpdateCheckState.Failed"/> result.
/// </para>
/// </remarks>
public sealed class UpdateChecker
{
	/// <summary>
	/// The only address the check requests.
	/// </summary>
	public const string ReleasesApiUrl = "https://api.github.com/repos/strokesgames/AssetRipperRemastered/releases?per_page=10";

	/// <summary>
	/// The product name sent in the User-Agent, followed by the running version.
	/// </summary>
	public const string ProductName = "AssetRipperRemastered";

	/// <summary>
	/// The media type GitHub recommends for its REST API.
	/// </summary>
	public const string AcceptMediaType = "application/vnd.github+json";

	/// <summary>
	/// The default limit for the whole check, from the request to the parsed answer.
	/// </summary>
	public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(5);

	/// <summary>
	/// Ten releases are normally well under 1 MiB, so anything larger is not a release list.
	/// </summary>
	private const int MaxResponseBytes = 4 * 1024 * 1024;

	private readonly HttpMessageHandler handler;
	private readonly TimeSpan timeout;

	/// <summary>
	/// Creates a checker.
	/// </summary>
	/// <param name="handler">The handler that sends the request. The checker does not dispose it.</param>
	/// <param name="timeout">The limit for the whole check.</param>
	public UpdateChecker(HttpMessageHandler handler, TimeSpan timeout)
	{
		ArgumentNullException.ThrowIfNull(handler);
		this.handler = handler;
		this.timeout = timeout;
	}

	/// <summary>
	/// Requests the release list and compares the newest release with <paramref name="current"/>.
	/// </summary>
	/// <param name="current">The version of the running build.</param>
	/// <param name="cancellationToken">Stops the check early.</param>
	/// <returns>The result. The task never faults.</returns>
	public async Task<UpdateCheckResult> CheckAsync(ReleaseVersion current, CancellationToken cancellationToken = default)
	{
		using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		timeoutSource.CancelAfter(timeout);
		CancellationToken token = timeoutSource.Token;
		try
		{
			using HttpRequestMessage request = CreateRequest(current);
			using HttpClient client = new(handler, disposeHandler: false);
			// The token source limits the whole check, so the client needs no timeout of its own.
			client.Timeout = Timeout.InfiniteTimeSpan;
			client.MaxResponseContentBufferSize = MaxResponseBytes;

			// WaitAsync keeps the limit even if a handler does not observe the token.
			using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, token).WaitAsync(token).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode)
			{
				return UpdateCheckResult.Failed(current, string.Create(CultureInfo.InvariantCulture, $"GitHub answered with HTTP status {(int)response.StatusCode}"));
			}

			byte[] body = await response.Content.ReadAsByteArrayAsync(token).WaitAsync(token).ConfigureAwait(false);
			GitHubRelease[]? releases = JsonSerializer.Deserialize(body, UpdateCheckJsonContext.Default.GitHubReleaseArray);
			if (releases is null)
			{
				return UpdateCheckResult.Failed(current, "the answer is not a release list");
			}

			return UpdateCheckResult.Compare(current, ReleaseSelector.SelectNewest(releases));
		}
		catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
		{
			return UpdateCheckResult.Failed(current, string.Create(CultureInfo.InvariantCulture, $"no answer within {timeout.TotalSeconds} seconds"));
		}
		catch (OperationCanceledException)
		{
			return UpdateCheckResult.Failed(current, "the check was cancelled");
		}
		catch (JsonException)
		{
			return UpdateCheckResult.Failed(current, "the answer is not a release list");
		}
		catch (HttpRequestException exception)
		{
			return UpdateCheckResult.Failed(current, exception.Message);
		}
		catch (Exception exception)
		{
			// Any other failure must also stay inside the check, because it runs unattended in the background.
			return UpdateCheckResult.Failed(current, exception.GetType().Name);
		}
	}

	/// <summary>
	/// Creates the request with only the User-Agent and Accept headers.
	/// </summary>
	/// <param name="current">The version of the running build, which becomes the User-Agent product version.</param>
	public static HttpRequestMessage CreateRequest(ReleaseVersion current)
	{
		HttpRequestMessage request = new(HttpMethod.Get, ReleasesApiUrl);
		request.Headers.UserAgent.Add(new ProductInfoHeaderValue(ProductName, current.ToString()));
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(AcceptMediaType));
		return request;
	}
}
