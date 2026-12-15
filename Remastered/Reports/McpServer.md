# MCP Server

AssetRipper's web interface already serves a [Model Context Protocol](https://modelcontextprotocol.io) endpoint at `/mcp` with two upstream tools (`get_version`, `is_premium_edition`). AssetRipperRemastered adds 26 tools to that endpoint, so an MCP client can load a game, inspect its assets, scenes and scripts, change settings, run exports and read their results without the form posts, log files and export folder walks that scripts needed before.

The tools are off by default. Without `--mcp-tools`, `/mcp` offers only upstream's two tools and `get_remastered_version`, which returns the AssetRipperRemastered version (see [ReleaseBuild.md](ReleaseBuild.md)). The flag changes nothing else in the web interface or the HTTP routes.

## Running it

Start AssetRipper headless on a fixed port with the tools enabled:

```
./AssetRipper.GUI.Free --headless --port 5731 --mcp-tools
```

On Windows, run `.\AssetRipper.GUI.Free.exe` with the same options.

- `--headless` opens no browser and never shows a dialog. The tools never open dialogs either way.
- `--port` must be fixed, because the client configuration names it. Any free port works; 5731 is only an example.
- `--log-path <file>` writes the log somewhere other than next to the executable.
- The published Native AOT executable needs nothing else. A framework-dependent Debug build needs the .NET 11 runtime (`DOTNET_ROOT`).

The server listens on `127.0.0.1` only. Use `http://127.0.0.1:<port>/mcp` in client configurations: the host must be `127.0.0.1` or `localhost`, and requests that carry a foreign `Origin` header (browser pages, browser-based inspectors) are rejected with 403, like every other route.

The transport is Streamable HTTP in stateless mode: every request is independent, so clients need no `initialize` handshake state and the server keeps no per-connection data. All state (the loaded game, jobs, caches, the log collector) lives in the process.

### Client setup

Claude Code:

```
claude mcp add --transport http assetripper http://127.0.0.1:5731/mcp
```

Codex (`~/.codex/config.toml`, or `codex mcp add assetripper --url http://127.0.0.1:5731/mcp`):

```toml
[mcp_servers.assetripper]
url = "http://127.0.0.1:5731/mcp"
startup_timeout_sec = 20
# Codex stops a tool call after 60 s by default. The waiting tools default to 45 s, so this is only needed for
# callers that pass waitSeconds or timeoutSeconds above 50.
tool_timeout_sec = 130
```

Codex speaks Streamable HTTP natively, so it needs no stdio bridge. AssetRipper offers no stdio transport; a client limited to stdio needs a separate stdio-to-HTTP bridge.

Cursor (`.cursor/mcp.json`):

```json
{ "mcpServers": { "assetripper": { "url": "http://127.0.0.1:5731/mcp" } } }
```

Any other client: POST JSON-RPC to `/mcp` with `Accept: application/json, text/event-stream`. Responses are either plain JSON or server-sent events whose last `data:` line holds the response; progress notifications arrive as earlier events of the same response.

## Conventions

**IDs.** Asset ids are `a:<bundle path>:<collection index>:<pathId>`, for example `a::6:24` (a collection of the root bundle) or `a:0:2:-5784` (a collection of the first child bundle). Collections are `c:<bundle>:<index>`, scenes `s:<bundle>:<index of the scene's first collection>`, bundles `b:<bundle>`, failed files `f:..` and resource files `r:..`. Tools that take an asset id also accept the web interface's asset path JSON (`{"C":{"B":{"P":[]},"I":6},"D":24}`) and `<collection name>#<pathId>`, which stays valid when the same game is loaded with its paths in another order.

IDs belong to the loaded game. Each loaded game gets a new load generation (`server_info`, `game_summary`), and paging cursors from another generation are rejected with `StaleCursor`.

**Budgets.** Every result is compact JSON. Tools with large output take `maxBytes` (default 8192, at most 32768) and stop adding rows or content before the budget is reached. Lists report `total`, `offset`, `returned` and `truncated`; paged lists add `nextCursor`, which the next call passes as `cursor`. The scene hierarchy pages by node with `offset`/`nextOffset`, and text views by character with `textOffset`/`nextTextOffset`.

**Markers in asset content.** `{"$more":N}` at the end of a list means N more items were left out; `{"$bytes":N,"sha1":..,"head":..}` replaces a byte array (head is the first 32 bytes in hex); `"{…}"` replaces an object below `maxDepth`; strings longer than 512 characters end with `…[+N chars]`; null references are `null`; other references are `{"fileID","pathID","id"}`, where `id` can be passed to `asset_get`. An `omitted` object counts what was left out.

**Errors.** A failed call returns `isError: true` and `{"error":{"code","message","hint"}}`. Codes: `NotLoaded`, `Busy`, `NotFound`, `InvalidArgument`, `StaleCursor`, `Refused`, `Failed`. The hint says what to do next, for example the field names of an asset when a field path did not match.

**Jobs.** Loading and exporting are jobs. `game_load` waits up to `waitSeconds` (default 45, at most 110) and then returns the result or `state: "Loading"`; `export_start` returns at once. `job_wait` blocks up to `timeoutSeconds` (default 45, at most 110) and returns `reason: finished | condition | timeout`; after a timeout, call it again. When the request carries a progress token, `job_wait` sends a progress notification at most once a second with the current and total step counts and the phase. Load ids are `l<n>`; export ids are `e<n>`, the export runner's job number, so exports started in the web interface can be followed too. Only one load or export runs at a time: while one runs, `game_load`, `game_reset`, `export_start` and `settings_update` return `Busy`.

## Tools

Read-only tools are marked `readOnlyHint`; all tools are marked `openWorldHint: false` because they only touch local files. `export_start` and `asset_save` are marked destructive because they can replace existing files, which they only do with `overwrite: true`.

### Server and game

| Tool | Parameters | Returns |
|---|---|---|
| `server_info` | none | Version, build, Remastered features, whether a game is loaded (name, Unity version, platform, backend), the running or latest job, the settings file |
| `game_load` | `paths[]` or `apk` + `obbs[]`; `expandPackages` (true); `waitSeconds` (45) | Job id and state; once loaded, the game summary, the load order, the Android validation summary for APKs, and the load's warning and error counts with the five most frequent templates |
| `android_check` | `apk`, `obbs[]` | The same report as `POST /Android/Validate`: per file kind, role, package name, version, naming convention, status and issue codes, and the load order |
| `game_reset` | none | Unloads the game |
| `game_summary` | `topClasses` (15) | Name, Unity versions, platform, backend (`Mono`, `IL2Cpp`, `CoreClr` or `Unknown`), `versionWarning` when the Unity version is not fully supported (Unity 7, or newer than 6000.7), counts (bundles, collections, assets, scenes, prefabs, MonoBehaviours with and without structure, MonoScripts, assemblies, resources, failed files, unreadable assets), the most frequent classes and the scenes |

`game_load` with `paths` loads files and folders as one game. With `expandPackages`, a folder that directly holds `.apk`, `.xapk` or `.aab` files is replaced by those files, because a folder load skips them. With `apk`, the APK and OBBs are validated and paired exactly like the Android import in the web interface; files with errors make the call return `Refused` with the validation summary. A load that finds no asset collections returns `Failed` and leaves nothing loaded.

```json
{"name":"game_load","arguments":{"paths":["/games/MyGame"]}}
{"name":"game_load","arguments":{"apk":"/games/game.apk","obbs":["/games/main.1.com.example.game.obb"],"waitSeconds":100}}
```

### Collections, assets and references

| Tool | Parameters | Returns |
|---|---|---|
| `collection_list` | `kind` (all, serialized, processed, virtual, scene), `nameContains`, `bundle`, `includeResources`, `includeFailed`, `offset`, `limit` (50), `cursor` | Collections with id, name, bundle, type, Unity version, platform, asset count and scene |
| `failed_files` | `includeStackTrace`, `maxStackChars` (600), `offset`, `limit` (25) | Files that failed to load with the first error line, unreadable assets by class, MonoBehaviours without structure by script |
| `asset_search` | `query` (name part), `className` (comma-separated), `classId`, `script`, `collection`, `scene`, `pathId`, `originalPath`, `unreadable`, `sort` (name, class, pathId, none), `offset`, `limit` (25), `cursor` | Matching assets with id, name, class, collection, scene, original path and script, plus counts by class |
| `asset_get` | `id`, `view` (info, json, yaml, text; default `info,json`), `fieldPaths[]`, `maxDepth` (6), `maxArrayItems` (20), `textOffset`, `includeDependencies` | The information object (class, class id, collection, scene, main asset, original path, available content kinds, key references, and for MonoScripts the export GUID and fileID), bounded JSON content or the selected fields, a page of YAML or text |
| `asset_refs` | `id`, `direction` (out, in, both), `includeNull`, `offset`, `limit` (50) | Outgoing references (field and target) and incoming references (source and field). Incoming references come from an index built on the first call for a game; `indexBuiltMs` reports its cost |
| `asset_save` | `id`, `path`, `kind` (auto, image, audio, model, font, video, text, yaml, json, raw), `format`, `overwrite` | Writes one file and returns its path, size, kind and MIME type, never the content |

Field paths select single values of large assets: `m_Name`, `m_Materials[0]`, `m_Components[2].m_Component`, `m_SavedProperties.m_Colors`, `m_SavedProperties.m_TexEnvs._MainTex.m_Texture`. Segments are field names, `[index]` for list and dictionary entries, keys of string-keyed dictionaries, and `Key`/`Value` for pairs. A path that matches nothing is listed under `missing`; if no path matched, the call fails with `NotFound` and the asset's field names in the hint.

```json
{"name":"asset_search","arguments":{"query":"Crate","className":"GameObject"}}
{"name":"asset_get","arguments":{"id":"a::4:2","view":"info","fieldPaths":["m_Shader","m_SavedProperties.m_Colors"]}}
{"name":"asset_save","arguments":{"id":"a::3:17","path":"/tmp/textures/","kind":"image","format":"png"}}
```

`asset_save` uses the same decoders as the web interface's image, audio, model, font and video views. A `path` that is an existing folder or ends with a separator receives a file named after the asset. Image formats are png, jpg, bmp, tga and exr; audio is written in its native format, or as wav when `format` is `wav` and the clip is Ogg.

### Scenes and GameObjects

| Tool | Parameters | Returns |
|---|---|---|
| `scene_hierarchy` | `scene` (id, name or path) or `root` (a GameObject or prefab id); `maxDepth` (3, or 16 with a filter); `maxNodes` (200); `nameContains`; `component`; `includeComponents` (true); `offset` | Without arguments, the scenes with path, GUID, collection count, root count and GameObject count. Otherwise the tree as flat nodes `{i, p, d, id, name, active, comps, children}`: index, parent index (-1 for roots), depth, component names (script class names for MonoBehaviours, Transform left out) and child count. Filters keep matching GameObjects and their ancestors |
| `gameobject_components` | `id` (GameObject, component or prefab), `includeFields`, `fieldsMaxBytes` (1024), `includeChildren` | The GameObject's name, state, layer, tag, hierarchy path, scene and prefab, and each component with class, enabled state, and for MonoBehaviours whether the structure was read and the script's id, full name, assembly, GUID and fileID. With `includeFields`, each component's values without the fields every component has |

```json
{"name":"scene_hierarchy","arguments":{"scene":"Main","maxDepth":2}}
{"name":"scene_hierarchy","arguments":{"scene":"Main","component":"Door"}}
{"name":"gameobject_components","arguments":{"id":"a::6:24","includeFields":true}}
```

### Scripts and GUIDs

| Tool | Parameters | Returns |
|---|---|---|
| `script_list` | `view` (scripts, assemblies), `query`, `assembly`, `ownership`, `usedOnly`, `offset`, `limit` (25), `cursor` | Scripts with id, full name, assembly, ownership, whether the type is present, instance count, and the GUID, fileID and export kind (decompiled, dll, builtin, package) the export will use; or assemblies with ownership, export kind, script and instance counts, restored package and Just Make It Compile shell state |
| `script_get` | `id` (a MonoScript or a MonoBehaviour using it) or `fullName` (+ `assembly`); `includeFields` (true); `includeMethods` | Base types, kind, Unity callbacks, serialized fields, optional method signatures, the export mapping, instance counts, and recovery status: Level 3 recovered and rejected methods with stub reasons, the Just Make It Compile shell decision and the package restoration decision |
| `guid_lookup` | exactly one of `guid`, `script`, `assetId`, `path`; optional `export` | Matches with GUID, fileID, kind (script, assembly, builtin, package, file) and source (computed, packageIndex, scan) |

Script GUIDs and fileIDs are deterministic: they are computed by the same script exporter the export uses, with the current Script Export Mode, Restore Package Script References plan and Just Make It Compile assemblies, so they are correct before any export. Every other asset gets a new GUID on each export; `guid_lookup` finds those by reading the `.meta` files of an export (by default the last project export started through MCP).

```json
{"name":"script_list","arguments":{"query":"Door"}}
{"name":"guid_lookup","arguments":{"guid":"3378d51f1a641be153430371c1cf8720"}}
{"name":"guid_lookup","arguments":{"path":"Assets/Corpus/Scenes/Main.unity"}}
```

### Settings

| Tool | Parameters | Returns |
|---|---|---|
| `settings_get` | `names[]`, `group` (import, processing, export), `details` (true) | Every setting of the settings page except the interface language: value, default, group, type, allowed values, whether it applies at load or export, whether it is a Remastered feature, and a description; plus the settings file state |
| `settings_update` | `values` (`{name: value}`), `reset`, `persist` | The settings that changed (old and new value), the rejected names with the reason, and whether the game must be loaded again |

Unlike `POST /Settings/Update`, an update changes only the settings it names. Enum values are accepted by name (any case) or number, Unity versions as strings. Import and processing settings, Script Content Level and Just Make It Compile take effect at the next load (`requiresReload`); the others apply to the next export. By default the settings file is written or deleted exactly as the settings page does it, following `SaveSettingsToDisk`; `persist: false` leaves the file alone.

The Remastered settings are `ScriptContentLevel` (its `Level3` value), `ShaderExportMode` (its `Decompile` value runs the Remastered shader decompiler, beta, where upstream's free edition exports dummy shaders), `JustMakeItCompile`, `RestorePackageScriptReferences`, `EnableStaticMeshSeparation` and `EnableShaderGraphReconstruction`. `EnableAssetDeduplication` is listed but has no effect.

```json
{"name":"settings_update","arguments":{"values":{"JustMakeItCompile":true,"RestorePackageScriptReferences":true,"ScriptExportMode":"Hybrid"}}}
```

### Exports and jobs

| Tool | Parameters | Returns |
|---|---|---|
| `export_start` | `path` (absolute folder), `kind` (project, primary, unitypackage), `overwrite`, `createSubfolder`, `settings` (`{name: value}`) | Job id, state, destination, package path, applied setting changes |
| `job_status` | `jobId` | State, phase, current and total steps, percent, elapsed time, estimate, destination, outcome message, and the job's warning and error counts |
| `job_wait` | `jobId`, `timeoutSeconds` (45), `untilState`, `untilCurrent` | The job status and why the wait ended |
| `export_control` | `action` (pause, resume, cancel) | The export status and whether the request changed anything |
| `export_report` | `jobId` or `path`; `sections` (files, failures, recovery, shaders, log, package); `maxItems` (10) | Files by folder and extension, collections that failed to export, script reference counts and restored packages from the recovery report, the shader recovery totals, platforms and three most common reasons, package entries and assets by folder for `.unitypackage` exports, grouped warnings of the job, and whether the path ID map was written |

`export_start` refuses a non-empty folder, an existing package and the Desktop, Documents and Downloads folders unless told otherwise (`overwrite` replaces the folder or package once the new export is complete; system folders need `createSubfolder`). Settings passed with the export are validated first; if one is rejected, nothing is changed or exported. Folder exports use the export runner's staging folder, so a cancelled export leaves the destination exactly as it was; see [ExportControls.md](ExportControls.md).

```json
{"name":"export_start","arguments":{"path":"/exports/MyGame","overwrite":true}}
{"name":"job_wait","arguments":{"jobId":"e3","untilCurrent":20}}
{"name":"export_control","arguments":{"action":"pause"}}
{"name":"job_wait","arguments":{"jobId":"e3","untilState":"Paused"}}
{"name":"export_report","arguments":{"jobId":"e3","sections":"files,failures,log"}}
```

### Recovery report and log

| Tool | Parameters | Returns |
|---|---|---|
| `recovery_report` | `source` (lastExport, path, plan), `path`, `include` (findings, references, missing, packages, jmic, level3, decompilerErrors), `maxItems` (20), `offset` | The settings, Unity version and backend; reference counts; missing script references (asset, GameObject path, GUID, fileID, script, reason); packages with version, evidence and mapped scripts; Just Make It Compile and Level 3 statistics; decompiler errors; and findings |
| `shader_report` | `source` (lastExport, path), `path`, `status` (Ok, Partial, Failed, Skipped), `output` (Decompiled, DummyFallback, Source), `name`, `passes`, `offset`, `maxItems` (20) | The shader settings, Unity version, totals, platforms and five most common reasons of the shader recovery report, and a page of matching shaders with path, platform, status, output, passes, variants written/found, reasons and Shader Graph outcome; with `passes`, each pass's status, variants and first reason |
| `log_summary` | `scope` (all, lastLoad, lastExport, `job:<id>`, `since:<seq>`), `minLevel` (warning), `category`, `contains`, `mode` (summary, messages), `top` (20), `samples` (1), `offset`, `limit` (50) | Line counts by level and category, the number of export progress lines, and messages grouped into templates with counts and samples; or a page of messages with sequence numbers. `nextSeq` is the scope to pass as `since:` next time |

`recovery_report` reads `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.json` (and the missing reference table of the Markdown report), which an export writes when Level 3, Just Make It Compile or Restore Package Script References is on. The Markdown table lists at most 500 missing references, so `missing.total` comes from the JSON counts and `missing.listed` gives the number of rows that can be paged. `source: plan` needs no export: it reports ownership and the package plan the export would use, with findings from the loaded game and the log.

Findings are suggestions with evidence; they never change settings. Each has a severity, a code, a message, a count with examples, and where a setting helps, the settings to pass to `settings_update` and whether a reload is needed:

| Code | Suggested fix |
|---|---|
| `MissingPackageScripts` | `RestorePackageScriptReferences: true` when scripts are missing and package assemblies exist |
| `MissingScripts` | none; lists the missing references |
| `DecompilerErrors`, `PostProcessedNetworking` | `JustMakeItCompile: true` (reload), or Hybrid export for networking libraries that rely on IL post-processing |
| `Il2CppStubs` | `ScriptContentLevel: Level3` (reload); native analysis needs the x86-64 build |
| `NativeAnalysisUnavailable` | load the x86-64 build |
| `MissingDependencies` | for an APK, load it with its OBB files; otherwise load the whole game folder |
| `AssembliesUnreadable` | none; names the cause when the IL2CPP metadata header shows it (missing, encrypted or obfuscated, unsupported version, truncated or damaged), otherwise says it is usually encrypted or modified IL2CPP metadata |
| `UnreadableAssets` | `ExportUnreadableAssets: true` |
| `FailedFiles` | read the stack traces with `failed_files` |
| `MonoBehavioursWithoutStructure`, `TextureConversion` | informational |

`shader_report` reads `AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json`, which an export writes when `ShaderExportMode` is `Decompile` (beta); without it, the tool answers `NotFound` with that hint. See [ShaderDecompilation.md](ShaderDecompilation.md).

The log summary comes from a collector registered with AssetRipper's logger when `--mcp-tools` is given. It does a small, bounded amount of work per log line: counters, one template lookup, and a ring buffer of the last 5,000 warnings and errors and 2,000 information lines, each cut to 1,000 characters. Export progress information lines, usually most of a large export's log, are only counted. Templates replace quoted text (`'…'`, `"…"`, `` `…` ``) with `*` and every word containing a digit with `#`, so the 53 `Dependency '…' wasn't found` warnings of a split APK loaded without its OBB become one template. The log file itself is unchanged.

## Typical workflows

Inspect a game without exporting it:

1. `game_load` with the game folder; the result contains the summary.
2. `asset_search` or `scene_hierarchy` to find ids.
3. `gameobject_components`, `asset_get` with field paths, `asset_refs direction=in`, `script_get`.

Check script recovery:

1. `settings_update` with `JustMakeItCompile` and `RestorePackageScriptReferences`, then `game_load` (Just Make It Compile applies while loading).
2. `export_start`, then `job_wait` until `reason` is `finished`.
3. `recovery_report` and `log_summary scope=lastExport`; apply suggested fixes with `settings_update` and export again.

Check shader decompilation (beta):

1. `export_start` with `settings: {"ShaderExportMode": "Decompile"}`, then `job_wait`.
2. `shader_report` for the totals; `shader_report status=Failed,Partial passes=true` for what is missing and why.

Android with OBB: `android_check` with the APK and OBBs, then `game_load` with `apk` and `obbs`.

## Token efficiency

- Results never include raw logs, file content or base64 data. `asset_save` writes files; `log_summary` groups messages.
- Default pages are small (25 to 50 rows, 200 scene nodes) and every list says how much it left out.
- Byte arrays are summarized, long lists and strings are cut with explicit markers, and `fieldPaths` read only the needed part of a large asset.
- The tool list is about 23 KB for the 26 tools, upstream's two and `get_remastered_version`. Descriptions stay under 300 characters and parameter descriptions under 100; a test enforces both.
- No result is sent twice: the tools return JSON text only, without a structured copy and output schema.

## Implementation

The tools are in `Source/AssetRipper.GUI.Web/MCP`, one class per area under `Tools/`, registered next to upstream's `BuildTools` by `RemasteredMcpTools.AddRemasteredMcpTools`, which does nothing unless `--mcp-tools` was given. The upstream edits are that registration line, handing the argument to it, and two internal accessors on `GameFileLoader` for the loaded game and export handler. The new argument is declared in its own partial `Arguments` file.

- Results are written with `Utf8JsonWriter` and returned as text, so no result type needs serialization metadata. Parameters use the source-generated `McpJsonContext`, combined with the SDK's own context; a test checks every tool parameter against it, because under Native AOT a missing type would only fail at run time.
- `BoundedAssetJsonWalker` walks assets like the web interface's JSON view, with the depth, list, string and byte budgets and field path selection described above.
- Statistics, the search index and the script GUID resolver are computed once per loaded game; the incoming reference index on first use. Dependency enumeration is capped at 50,000 references per asset, because the enumeration of some engine settings assets (NavMeshSettings, PhysicsManager) does not end.
- Exports run on the shared export runner, the same one the web interface's export buttons use.
- Tests are in `Source/AssetRipper.GUI.Web.Tests/Mcp`: tool registration over HTTP, every tool on a small in-memory game, the walker, paging, settings changes, the log collector, fake exports with pause, resume and cancel, a real primary content export, loads with a fake loader, and the recovery findings.

## Benchmark

A standard-library Python harness kept with the validation tools runs each task both ways on the same executable: the legacy way (writing the settings file, launching the server, form posts, reading logs, export folders and HTML pages) and through the MCP tools. It records every request, file read and launch with its time and returned bytes.

A local Windows x64 release build of 2.0.0-remastered.1's code (packed like the release archive, made before the last two upstream commits were merged) on the 6000.0.79f1 Mono corpus build, three runs per task and approach, medians; 81 of 81 runs succeeded. "Cold" starts the server inside the run, as the legacy workflow always does; "server running" reuses one running server, which is how a coding tool normally works.

| Task | Legacy (cold) | MCP (cold) | MCP (server running) |
|---|---|---|---|
| T1 Load and summarize | 1.13 s, 5 calls, 35.3 KB | 1.15 s, 2 calls, 10.6 KB | 0.58 s, 1 call, 1.9 KB |
| T2 Inspect the Crate prefab | 1.17 s, 14 calls, 95.2 KB | 1.16 s, 5 calls, 16.0 KB | 11 ms, 3 calls, 5.9 KB |
| T3 Main scene hierarchy to depth 2 | 6.03 s, 5 calls, 131.0 KB | 1.13 s, 4 calls, 16.9 KB | 13 ms, 2 calls, 6.7 KB |
| T4 Door script GUID and users | 5.88 s, 7 calls, 284.5 KB | 1.20 s, 7 calls, 14.4 KB | 26 ms, 5 calls, 4.3 KB |
| T5 Recovery check with JMIC and RPSR | 5.75 s, 5 calls, 58.9 KB | 5.92 s, 8 calls, 19.6 KB | 5.25 s, 7 calls, 11.0 KB |
| T6 APK with OBB: validate and load | 5.65 s, 4 calls, 20.8 KB | 5.60 s, 3 calls, 12.6 KB | 5.01 s, 2 calls, 4.0 KB |
| T7 Export pause and resume | 11.08 s, 11 calls, 24.8 KB | 11.18 s, 10 calls, 15.7 KB | 7.16 s, 8 calls, 5.5 KB |
| T8 .unitypackage export | 6.07 s, 4 calls, 3.97 MB | 6.19 s, 6 calls, 15.6 KB | 2.10 s, 4 calls, 5.5 KB |
| T9 Diagnose a split APK loaded without its OBB | 5.43 s, 3 calls, 23.0 KB | 5.52 s, 4 calls, 13.4 KB | 4.92 s, 3 calls, 4.8 KB |

Calls count requests, MCP calls, file reads and settings writes. Sizes are in decimal units (1 KB = 1,000 bytes) and cover everything returned to the caller, including the JSON-RPC envelope and SSE framing. The answers are 1.6 to 255 times smaller from a cold start. Inspection tasks (T3, T4) no longer need an export. Tasks dominated by loading or exporting (T5 to T9) take about the same time either way.

## Limitations

- The transport is stateless, so the server cannot push anything outside a running call: no resource or list change notifications, no log streaming, no sampling or elicitation. Long work is a job that is polled; progress notifications only arrive during `job_wait`.
- IDs depend on load order: the same game loaded with its paths in another order gets different collection indices. `<collection name>#<pathId>` stays stable.
- Asset GUIDs other than script, assembly and built-in GUIDs change on every export, so `guid_lookup` only finds them in a specific export, by name, which is ambiguous for duplicate names.
- The web interface and the tools share one loaded game. A load started in the web interface while a tool runs is not blocked by the tools.
- `monoBehavioursWithoutStructure` counts MonoBehaviours whose structure is known to be missing; structures that are read lazily are only counted once something has read them.
- The text view of a MonoScript is the same stub the web interface shows; decompiled source is not available per script.
- No resources or prompts are offered; the server instructions describe the workflow instead.
- The Debug build stops on a `Debug.Assert` in the sprite processor for some real games; use the Release build for real games.
- The tools read and write any local path the process can access, without authentication. They are off by default; enable them only on machines where every local process is trusted.
