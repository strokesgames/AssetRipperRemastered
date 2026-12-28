# Update Check

When AssetRipperRemastered starts, it asks GitHub for the newest AssetRipperRemastered release in the background. If that release is newer than the running build, every page of the web interface shows a slim bar above the menu:

> A newer version of AssetRipperRemastered is available: 2.0.0-remastered.2. You are using 2.0.0-remastered.1. **Download**

The Additional Features tab of the settings page has a line about the outcome below the setting: that the newest version is running, that there is a newer one, or that the check failed. It is there once the check has finished.

"Download" opens the release page on GitHub in a new tab. The close button hides the bar until the browser tab is closed. In headless mode the same news is one line in the console and the log.

The check never delays anything: it starts after the web server is listening, runs on a background thread, gives up after about five seconds, and nothing waits for it. Any failure (offline, timeout, rate limit, an error page, an unreadable answer) means no bar and at most one log line.

## What is checked

The check sends exactly one request per start:

```
GET https://api.github.com/repos/strokesgames/AssetRipperRemastered/releases?per_page=10
User-Agent: AssetRipperRemastered/2.0.0-remastered.1
Accept: application/vnd.github+json
```

- No token, cookie or other header is sent, and no other address is contacted: redirects are not followed. The User-Agent holds only the product name and the version without the commit hash. The upstream `HttpClientBuilder` is not used, because its User-Agent also describes the operating system, its version and the amount of memory.
- The list endpoint is used because `/releases/latest` ignores pre-releases, and the first AssetRipperRemastered releases are pre-releases.
- Drafts are skipped. Pre-releases count like any other release. Releases whose tag is not a version (see below) are ignored.
- The newest release is the one with the highest version, not the most recent date, so a fix published later for an older line does not hide a newer release. Of two releases with the same version, the one GitHub lists first wins.
- The link is the release's `html_url` when it is an `https` address on `github.com`; otherwise it falls back to the releases page, `https://github.com/strokesgames/AssetRipperRemastered/releases`.
- The answer may be at most 4 MiB; ten releases are normally far below 1 MiB.

## Versions

Release tags are the AssetRipper version the release is built on plus `-remastered.<N>`, the Remastered release number: `v2.0.0-remastered.1`, `v2.0.0-remastered.2`, `v2.0.1-remastered.1`.

`ReleaseVersion` accepts exactly these forms:

| Form | Example | Meaning |
|---|---|---|
| `X.Y.Z` | `2.0.0` | An AssetRipper version without a release number |
| `X.Y.Z-remastered.N` | `2.0.0-remastered.12` | Release N built on AssetRipper X.Y.Z |
| `X.Y.Z-remastered` | `2.0.0-remastered` | A release built from a tag without a number; the same as `X.Y.Z` |
| either one with a leading `v` | `v2.0.0-remastered.1` | The same version |
| either one with build metadata | `2.0.0-remastered.1+abcdef` | The same version; the metadata is ignored |

Numbers have no leading zeros and a release number starts at 1, as in semantic versioning. Anything else, for example `2.0.0.0`, `2.0.0-rc1`, `2.0.0-r1`, `2.0.0-remastered.0`, a local build (`2.0.0-remastered.local`), a CI build (`2.0.0-remastered.ci.42`) or text with spaces, is not a version: it never causes a notice, so development builds never point at a release.

The order compares the AssetRipper version first and the release number second, with no number lowest:

`2.0.0 < 2.0.0-remastered.1 < 2.0.0-remastered.2 < 2.0.0-remastered.10 < 2.0.1 < 2.0.1-remastered.1 < 2.1.0`

This deliberately differs from semantic versioning, where a suffix would make a pre-release that sorts before `2.0.0`.

The notice appears only when the newest release is strictly newer than the running build.

### The running version

The running version is the informational (product) version of the assembly that holds `AssetRipperRuntimeInformation`, for example `2.0.0-remastered.1+<commit>` for a release published with `-p:VersionSuffix=remastered.1`, and `2.0.0+<commit>` for any other build. `AssetRipperRuntimeInformation.Build.Version` cannot be used for this: it is the assembly version, `2.0.0.0`, which never holds the release number, so a release build would always look older than its own release. If the informational version is missing, `Build.Version` is used, which is not a version in the sense above, so nothing is shown.

A build whose own version is not a version in the sense above makes no request and shows nothing; the log says why. A build without a release number, such as a local Debug build, counts as older than the first release of the same AssetRipper version, so it shows the notice once `v2.0.0-remastered.1` exists.

## Turning it off

- **Setting.** "Check for Updates at Startup" in the Export section of the settings page, stored as `CheckForUpdates` in `ExportSettings`. It defaults to **on**. This is a deliberate exception to the rule that settings AssetRipperRemastered adds default to off: a notice that has to be switched on first would reach almost nobody. The setting only controls a background request and never changes what is loaded or exported. Like every other setting it is kept across restarts only when "Save Settings to Disk" is also on; settings files saved before this option existed keep the check on.
- **Command line.** `--no-update-check` turns the check off for that run, whatever the setting says.

When the check is off, no request is made at all. The setting is read when the check would start and on every status request, so turning it off hides a notice that was already found, and turning it on later in the same run starts the check (once per run).

## Privacy

The privacy page has one more sentence:

> At startup, this app asks GitHub (api.github.com) for the newest AssetRipperRemastered release with a standard HTTPS request whose User-Agent contains the app version; like any web request it shows GitHub your IP address, and it sends no files, settings or other data; to turn this off, clear "Check for Updates at Startup" with "Save Settings to Disk" on in the settings, or start the app with --no-update-check.

Like any web request, the check shows GitHub the computer's IP address and the time of the request, so the sentence names the IP address. It names "Save Settings to Disk" because settings are only kept across restarts when that option is on: clearing the check without it hides the notice for the current run, but the next start checks again.

## Failure behavior

| Situation | Result |
|---|---|
| Offline, DNS failure, connection refused, TLS failure | `Failed`, no notice, one log line |
| No answer within 5 seconds (also when the request handler ignores cancellation) | `Failed`, no notice, one log line |
| HTTP 403 or 429 (rate limit), 404 (repository missing or private), 5xx, redirects (never followed) | `Failed`, no notice, one log line with the status code |
| Malformed JSON, an object instead of a list, `null`, wrong field types | `Failed`, no notice, one log line |
| Empty list, only drafts, no tag that is a version | `UpToDate`, nothing shown or logged |
| Newest release equal to or older than the running build | `UpToDate`, nothing shown or logged |
| Running version not in the accepted format | `Failed` without a request, no notice, one log line |
| Turned off by the setting or the command line | `Disabled`, no request, nothing logged |

No exception leaves the check, so nothing reaches the web interface and no dialog is ever shown. The log lines are:

```
System : A newer version of AssetRipperRemastered is available: 2.0.0-remastered.2 (you are using 2.0.0-remastered.1): https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.2
System : Could not check for a newer version of AssetRipperRemastered: GitHub answered with HTTP status 404
```

## HTTP API

`GET /Update/Status` answers at once, without waiting for the check, with `Cache-Control: no-store`:

```json
{"state":"UpdateAvailable","updateAvailable":true,"currentVersion":"2.0.0-remastered.1","latestVersion":"2.0.0-remastered.2","releaseUrl":"https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.2","message":"A newer version of AssetRipperRemastered is available: 2.0.0-remastered.2. You are using 2.0.0-remastered.1."}
```

| Field | Meaning |
|---|---|
| `state` | `Disabled`, `Pending` (still running), `UpToDate`, `UpdateAvailable` or `Failed` |
| `updateAvailable` | True only when a strictly newer release was found |
| `currentVersion` | The running version without build metadata, or null before the check finished or when it is not a version |
| `latestVersion` | The newest release's version, or null when none was found |
| `releaseUrl` | The release page when an update is available, otherwise null |
| `message` | The localized notice text when an update is available, otherwise null |

The route is in the OpenAPI document. Other code in the process can read the same information from `UpdateCheckService.Shared` (`GetStatus()` and `Result`).

## Design

The code is in `Source/AssetRipper.GUI.Web/UpdateCheck`:

| File | Role |
|---|---|
| `ReleaseVersion` | Parser and comparer for the version forms above |
| `GitHubRelease`, `UpdateCheckJsonContext` | The four fields read from the API answer (`tag_name`, `html_url`, `draft`, `prerelease`), parsed with source-generated JSON metadata, so NativeAOT needs no reflection |
| `ReleaseSelector`, `LatestRelease` | Picks the newest published release and checks its link |
| `UpdateChecker` | Sends the request through a given `HttpMessageHandler`, bounds the whole check with one timeout, and turns every failure into a result |
| `UpdateCheckService` | Runs the check once per process on a background thread, keeps the result, logs the outcome; `Shared` is the instance the web interface uses |
| `UpdateStatus`, `UpdateCheckState` | The JSON body of the status route |
| `UpdateCheckEndpoints` | Maps the status route and the script, and starts `Shared` from `ApplicationStarted` |
| `UpdateNotice` | Writes the hidden bar and the deferred script reference |
| `StaticContent/js/update_notice.js` | Fetches the status, retries once a second while it is `Pending` (at most ten times), fills in the bar with `textContent` and shows it; the close button stores the dismissed version in `sessionStorage` |

The bar is written hidden, so without scripts, before the check has finished, and when it failed or is off, nothing is visible. The script only shows it for a status with `updateAvailable` true and an `https://github.com/` link.

Edits to upstream files are one line each where possible:

| File | Change |
|---|---|
| `DefaultPage.cs` | Writes the bar as the first element of the body, above the menu |
| `WebApplicationLauncher.cs` | Passes `--no-update-check` to the service and maps the routes |
| `Arguments.cs` | The `--no-update-check` switch |
| `AppJsonSerializerContext.cs` | `UpdateStatus`, so the route and the OpenAPI document work under NativeAOT |
| `AssetRipper.GUI.Web.csproj` | Embeds the script |
| `PrivacyPage.cs` | The privacy sentence |
| `ExportSettings.cs` | The `CheckForUpdates` setting and its line in `Log()` |
| `SettingsPage.cs`, `SettingsPage.g.cs` | The checkbox (the generated file is regenerated) |
| `Localizations/en_US.json` | Setting label and description, notice text, Download, Dismiss, privacy sentence |

## Limitations

- The check runs once per start. A release published while the program runs is noticed at the next start.
- A local build without a release number shows the notice as soon as any release of the same AssetRipper version exists. Use `--no-update-check` or the setting for development builds.
- Releases older than the ten most recent ones are not seen. Since the newest release is picked by version, this matters only if more than ten releases are published after a newer one.
- `sessionStorage` belongs to one browser tab, so a dismissed notice comes back in a new tab. Every start uses a new port, which also resets it.
- The notice text is in English until translations add `update_available_message`; other languages fall back to English like every other new text.
- GitHub limits unauthenticated requests to 60 per hour per IP address. Starting the program more often than that gives `Failed` with HTTP 403 for the rest of the hour, which shows nothing.
- The release workflow also accepts tags with more after the release number, such as `v2.0.0-remastered.1.hotfix-2`. A build from such a tag has no comparable version, so it never shows the notice, and such a release is never offered as an update.

## Tests

In `AssetRipper.GUI.Web.Tests/UpdateCheck` (all offline: requests go to a fake `HttpMessageHandler`):

- `ReleaseVersionTests`: every accepted form and its normalized text; 32 rejected forms (four-part versions, `rc` and `remastered` suffixes, `r0`, leading zeros, whitespace, newline, overflow, non-ASCII digits, bad build metadata); the ordering pairs from the specification; every pair of a ten-entry ordering table; equality across the `v` prefix and build metadata.
- `ReleaseSelectorTests`: empty list, drafts skipped even when newer, only drafts, pre-releases considered, newest by version and not by list order, null entries and non-version tags ignored, the first of two equal versions wins, and which `html_url` values are used as links.
- `UpdateCheckerTests`: newer, equal and older releases, a build without release number, an empty list, a newer draft; the exact request (GET, the one URL, only `User-Agent` and `Accept`, no body); timeout with a handler that observes cancellation and with one that ignores it; cancellation by the caller; network, TLS, I/O and other exceptions; HTTP 301, 403, 404, 429, 500 and 503 with a valid body; eight malformed bodies; releases with missing fields and a foreign link; the checker does not dispose the handler.
- `UpdateCheckServiceTests`: disabled means no handler is created and no request is made; a newer release gives the notice data and the localized message; equal or newer builds show nothing; unparsable running versions make no request; `Pending` while the check runs without waiting for it; the check runs only once; turning the setting on later starts it and turning it off hides a found update; a failing handler factory; HTTP errors; the handler of the shared service follows no redirects and keeps no cookies; the running version of the test build parses; a message template with stray braces.
- `UpdateCheckEndpointsTests`: the JSON property names and values with the no-cache header, `Pending` and `Disabled` bodies, the route with `--no-update-check` set (it reports `Disabled` and the shared service makes no request), mapping the routes without starting the check, and the `--no-update-check` switch name.
- `UpdateNoticeTests`: the bar is hidden with its role and status route, the Download link opens a new tab with `rel="noopener noreferrer"` and no address, the dismiss button is labelled and does not submit, the script is deferred; five pages have exactly one bar inside the body above the menu; the embedded script only shows an available update, uses `textContent` and never `innerHTML`; the privacy sentence names the IP address, "Save Settings to Disk" and `--no-update-check`; the notice text has both placeholders.
- `UpdateCheckSettingsTests`: the default is on; a settings file without the key keeps it on and `false` round-trips; the checkbox and its description are on the settings page, reflect the setting, and posting the settings form turns it on and off.

## Validation

The Debug GUI was started headless on a random port:

| Run | Result |
|---|---|
| Default settings | `/Update/Status` answered `Pending` at once, then `Failed` with `currentVersion` `2.0.0` (the repository was still private at the time, so GitHub answered 404). The console and the log had one line: "Could not check for a newer version of AssetRipperRemastered: GitHub answered with HTTP status 404". Pages carried the hidden bar before the menu, `/js/update_notice.js` was served, the settings page showed the checkbox checked, and the OpenAPI document listed the route with the `UpdateStatus` schema. |
| `--no-update-check` | `/Update/Status` answered `Disabled`; nothing about the check was logged. |
| Browser, with the status route's answer replaced by an available update | The bar appeared above the menu in the dark theme with the message and a Download link to the release page; the close button hid it, stored the version in `sessionStorage`, and a second run of the script left it hidden. With the real answer (`Failed`) the bar stayed hidden. |
