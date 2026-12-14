using AssetRipper.Import;
using AssetRipper.Import.Logging;
using System.Net.Http;
using System.Reflection;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// Runs the update check once per process in the background and keeps its result for the web interface and other code.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Shared"/> is started when the web server is listening, in the interface and in headless mode alike.
/// Nothing waits for it: <see cref="GetStatus"/> answers at once, with <see cref="UpdateCheckState.Pending"/> while the check runs.
/// When the check is turned off, no request is made at all.
/// </para>
/// <para>
/// The outcome is written to the log as at most one line: the newer version and its page when there is one, or the
/// reason when the check failed. An up-to-date build logs nothing.
/// </para>
/// </remarks>
public sealed class UpdateCheckService
{
	private readonly Lock gate = new();
	private readonly string? runningVersion;
	private readonly Func<bool> isEnabled;
	private readonly Func<HttpMessageHandler> createHandler;
	private readonly TimeSpan timeout;
	private Task? check;
	private UpdateCheckResult? result;

	/// <summary>
	/// Creates a service.
	/// </summary>
	/// <param name="runningVersion">The version text of the running build, for example <c>2.0.0-remastered.1+abcdef</c>.</param>
	/// <param name="isEnabled">Whether the check may run. It is asked every time, so a changed setting takes effect at once.</param>
	/// <param name="createHandler">Creates the handler for the request. The service disposes it after the check.</param>
	/// <param name="timeout">The limit for the whole check.</param>
	public UpdateCheckService(string? runningVersion, Func<bool> isEnabled, Func<HttpMessageHandler> createHandler, TimeSpan timeout)
	{
		ArgumentNullException.ThrowIfNull(isEnabled);
		ArgumentNullException.ThrowIfNull(createHandler);
		this.runningVersion = runningVersion;
		this.isEnabled = isEnabled;
		this.createHandler = createHandler;
		this.timeout = timeout;
	}

	/// <summary>
	/// The service used by the web interface. It is enabled unless <see cref="DisabledByCommandLine"/> is set or the
	/// <c>CheckForUpdates</c> setting is off.
	/// </summary>
	public static UpdateCheckService Shared { get; } = new(ReadRunningVersion(), IsEnabledForThisProcess, CreateHandler, UpdateChecker.DefaultTimeout);

	/// <summary>
	/// Set by the <c>--no-update-check</c> command line switch. It turns <see cref="Shared"/> off for the whole run, whatever the setting says.
	/// </summary>
	public static bool DisabledByCommandLine { get; set; }

	/// <summary>
	/// Whether the check may run now.
	/// </summary>
	public bool IsEnabled => isEnabled();

	/// <summary>
	/// The outcome of the finished check, or null while it has not finished or was never started.
	/// </summary>
	public UpdateCheckResult? Result
	{
		get
		{
			lock (gate)
			{
				return result;
			}
		}
	}

	/// <summary>
	/// A task that completes when the started check has finished, or a completed task if none was started.
	/// </summary>
	public Task Completion
	{
		get
		{
			lock (gate)
			{
				return check ?? Task.CompletedTask;
			}
		}
	}

	/// <summary>
	/// Starts the check in the background, unless it is turned off or was already started. Returns at once.
	/// </summary>
	public void EnsureStarted()
	{
		if (!IsEnabled)
		{
			return;
		}
		lock (gate)
		{
			check ??= Task.Run(RunAsync);
		}
	}

	/// <summary>
	/// Returns the current state for the web interface, and starts the check if it is enabled but was not started yet.
	/// </summary>
	public UpdateStatus GetStatus()
	{
		if (!IsEnabled)
		{
			return UpdateStatus.Disabled;
		}
		EnsureStarted();
		UpdateCheckResult? finished = Result;
		return finished is null ? UpdateStatus.Pending : UpdateStatus.FromResult(finished);
	}

	/// <summary>
	/// Reads the version of the running build.
	/// </summary>
	/// <remarks>
	/// <see cref="AssetRipperRuntimeInformation.Build.Version"/> is the assembly version, such as 2.0.0.0, which never holds
	/// the Remastered release number. The informational version of the same assembly does: 2.0.0-remastered.1+&lt;commit&gt; for a
	/// release built with <c>-p:VersionSuffix=r1</c>, and 2.0.0+&lt;commit&gt; for any other build.
	/// </remarks>
	public static string? ReadRunningVersion()
	{
		return typeof(AssetRipperRuntimeInformation).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
			?? AssetRipperRuntimeInformation.Build.Version;
	}

	private async Task RunAsync()
	{
		UpdateCheckResult finished = await CheckAsync().ConfigureAwait(false);
		lock (gate)
		{
			result = finished;
		}
		try
		{
			Log(finished);
		}
		catch (Exception)
		{
			// A failing log target must not fault the background task; the result is already stored.
		}
	}

	private async Task<UpdateCheckResult> CheckAsync()
	{
		if (!ReleaseVersion.TryParse(runningVersion, out ReleaseVersion current))
		{
			// A build whose version cannot be compared could only show a wrong notice, so it makes no request.
			return UpdateCheckResult.Failed(null, $"the running version '{runningVersion}' has no release number format");
		}
		try
		{
			using HttpMessageHandler handler = createHandler();
			return await new UpdateChecker(handler, timeout).CheckAsync(current).ConfigureAwait(false);
		}
		catch (Exception exception)
		{
			return UpdateCheckResult.Failed(current, exception.GetType().Name);
		}
	}

	private static void Log(UpdateCheckResult finished)
	{
		if (finished is { State: UpdateCheckState.UpdateAvailable, Current: ReleaseVersion current, Latest: LatestRelease latest })
		{
			Logger.Info(LogCategory.System, $"A newer version of AssetRipperRemastered is available: {latest.Version} (you are using {current}): {latest.Url}");
		}
		else if (finished.State is UpdateCheckState.Failed)
		{
			Logger.Info(LogCategory.System, $"Could not check for a newer version of AssetRipperRemastered: {finished.FailureReason}");
		}
	}

	private static bool IsEnabledForThisProcess()
	{
		return !DisabledByCommandLine && GameFileLoader.Settings.ExportSettings.CheckForUpdates;
	}

	/// <summary>
	/// Creates the handler that <see cref="Shared"/> sends its request with.
	/// </summary>
	/// <remarks>
	/// Redirects are not followed, so the check never contacts any address other than <see cref="UpdateChecker.ReleasesApiUrl"/>;
	/// a redirect answer counts as a failed check. No cookies are kept or sent, and connecting is limited to
	/// <see cref="UpdateChecker.DefaultTimeout"/>.
	/// </remarks>
	public static SocketsHttpHandler CreateHandler()
	{
		SocketsHttpHandler handler = new();
		handler.AllowAutoRedirect = false;
		handler.ConnectTimeout = UpdateChecker.DefaultTimeout;
		handler.UseCookies = false;
		return handler;
	}
}
