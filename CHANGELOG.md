# Changelog

Changes in AssetRipperRemastered on top of upstream AssetRipper. Upstream's own changes come in through regular merges and are not repeated here.

## Unreleased

### Added

- **Android APK + OBB import.** The Commands page has a new "Android Game (APK + OBB)" section: pick the APK, optionally add its main and patch OBB files, and load them together as one game. Each file is checked as you add it (package name, version code, expansion file naming, archive contents) and problems are shown before loading. Also available over HTTP as `POST /Android/Validate` and `POST /Android/Load`. See [AndroidApkObbImport.md](Remastered/Reports/AndroidApkObbImport.md).

- **Export Unity Package.** A new button next to the other export buttons (and `POST /Export/UnityPackage`) writes the loaded game as one `.unitypackage`. GUIDs, `.meta` files, folder layout and references between assets are kept. Files the project export writes without a `.meta` file (interfaces and helper scripts, assembly definitions, copied streaming assets) get a GUID derived from their path, so the packaged scripts still compile. An existing package is only replaced after you confirm, and only once the new one is complete. See [UnityPackageExport.md](Remastered/Reports/UnityPackageExport.md).
- **Pause, resume and cancel exports.** Unity project, primary content and Unity package exports started from the Commands page show a progress panel with Pause, Resume and Cancel buttons. Pausing keeps the progress, resuming carries on from the same spot, and cancelling deletes the unfinished export without touching what was already in the destination. Also available over HTTP: `GET /Export/Status`, `POST /Export/Pause`, `POST /Export/Resume`, `POST /Export/Cancel`. The export requests themselves still return when the export is over, so existing scripts keep working. See [ExportControls.md](Remastered/Reports/ExportControls.md).
- **Unity 7 and CoreCLR games (experimental).** Reads Unity 7's serialized file formats 27 to 29 and type tree blob version 35. Unity 7 Windows games built on CoreCLR are detected as **CoreCLR** (a new scripting backend, not Mono): their scripts are found in the `Managed` folder next to the executable and loaded with the right core library. Unity's generated registration types are left out of decompiled scripts so the project compiles in Unity 7. Loading a Unity 7 game shows a warning, because shaders, compute shaders and animation clips from Unity 7 builds can't be read yet. See [Unity7CoreClrSupport.md](Remastered/Reports/Unity7CoreClrSupport.md).
- **MCP server tools.** Started with `--mcp-tools`, the local `/mcp` endpoint offers 27 tools for MCP-compatible coding tools: loading games and APK + OBB sets, a game summary, asset search and inspection by name, class, collection or PathID, GameObject components, scene hierarchies, references in both directions, scripts and their GUIDs, settings including every Remastered feature, asynchronous exports (project, primary content, .unitypackage) with status, pause, resume and cancel, aggregated log summaries, failed files and an actionable recovery report. Responses are compact JSON with paging and size caps. Works fully offline. Setup for Claude Code, Codex and Cursor is in [McpServer.md](Remastered/Reports/McpServer.md). Without the flag, `/mcp` is unchanged.

### Changed

- **Release builds like upstream's.** Releases ship as the same six archives as official AssetRipper (Windows, Linux and macOS, x64 and ARM64), each with the executable and its native library and nothing else: no debug symbols, settings files or logs. They are built by a fork-only workflow (`remastered-release.yml`) that never publishes on its own. The script recovery package index is now Zstandard-compressed, cutting it from 843 KB to 195 KB. See [ReleaseBuild.md](Remastered/Reports/ReleaseBuild.md).
- **Version shown everywhere.** Builds report `<AssetRipper version>-remastered.<n>` (for example `2.0.0-remastered.1`) in the page footer, the log, the Windows file properties and the `get_remastered_version` MCP tool. The upstream version stays visible, and `get_version` is unchanged.
- Exports started from the web interface write into a `<name>.partial-<random>` folder next to the destination and only replace the destination once they are complete (the confirmation is still asked first). Before, the destination was deleted at the start. Only one export can run at a time.

### Fixed

- Loading an APK with both a main and a patch OBB no longer fails with "2 Android obb game stuctures has been found". Files in the patch OBB now override the same files in the main OBB. Loading an APK on its own or with one OBB is unchanged.
