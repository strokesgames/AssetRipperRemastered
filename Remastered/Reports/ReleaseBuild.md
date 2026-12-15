# Release Build

AssetRipperRemastered releases are built and packaged the way AssetRipper's own releases are. The only visible difference is the archive name: `AssetRipperRemastered_<platform>` instead of `AssetRipper_<platform>`. The files inside, the executable name and the way it is started are the same, so instructions written for AssetRipper apply unchanged.

The release builds come from a fork-only workflow, `.github/workflows/remastered-release.yml`, and can be reproduced on a developer machine with `Remastered/Tools/package-release.ps1`. Neither touches upstream's workflows, project files or build settings: the few release-only settings are passed on the `dotnet publish` command line.

## What a release contains

| Asset | Format | Files |
|---|---|---|
| `AssetRipperRemastered_win_x64.zip` | zip (Deflate) | `AssetRipper.GUI.Free.exe`, `capstone.dll`, `compile_time.txt` |
| `AssetRipperRemastered_win_arm64.zip` | zip (Deflate) | `AssetRipper.GUI.Free.exe`, `capstone.dll`, `compile_time.txt` |
| `AssetRipperRemastered_linux_x64.tar.xz` | tar.xz | `AssetRipper.GUI.Free` (mode 0755), `libcapstone.so`, `compile_time.txt` |
| `AssetRipperRemastered_linux_arm64.tar.xz` | tar.xz | `AssetRipper.GUI.Free` (mode 0755), `libcapstone.so`, `compile_time.txt` |
| `AssetRipperRemastered_mac_x64.tar.xz` | tar.xz | `AssetRipper.GUI.Free` (mode 0755), `libcapstone.dylib`, `compile_time.txt` |
| `AssetRipperRemastered_mac_arm64.tar.xz` | tar.xz | `AssetRipper.GUI.Free` (mode 0755), `libcapstone.dylib`, `compile_time.txt` |

Every archive is flat (no top-level folder) and holds exactly these three files, like AssetRipper 2.0.0's archives:

- **The executable** is a single Native AOT binary with every library, the web interface, its scripts and styles, the localizations, the OpenAPI and Swagger pages and the MCP server compiled in. It needs no .NET runtime. On Windows it is a console program and is not code-signed; on macOS it has the linker's ad-hoc signature only. Both are the same as upstream.
- **capstone** is the native disassembler used for IL2CPP analysis. It must stay next to the executable.
- **`compile_time.txt`** holds the output of `date -u` at build time, for example `Sun Dec 13 22:44:26 UTC 2026`. The log reports it as "UTC Compile Time", and it is "Unknown" without the file.

Nothing else goes in: no `.pdb`, `.dbg` or `.dSYM` symbols, no `appsettings*.json`, no `*.staticwebassets.endpoints.json`, no logs, no `AssetRipper.Settings.json` and no `temp` folder.

## How it matches AssetRipper's releases

| | AssetRipper 2.0.0 | AssetRipperRemastered |
|---|---|---|
| Release tag | `2.0.0` | `v2.0.0-remastered.1` (the AssetRipper version plus a Remastered number) |
| Platforms and runners | `publish.yml`: windows-latest for win-x64 and win-arm64, ubuntu-22.04, ubuntu-22.04-arm, macos-15 for both macOS targets | The same matrix, copied entry for entry. A test fails if the two drift apart. |
| Build command | `dotnet publish -c Release -r <rid>` in `Source/AssetRipper.GUI.Free` | The same, plus `-p:VersionSuffix=<suffix> -p:DebugType=none -p:SatelliteResourceLanguages=en` |
| Project settings | `AssetRipper.GUI.Free.csproj` and `Source/Directory.Build.props` (Native AOT, size-optimized, invariant globalization, trimmed) | Unchanged |
| Files packed | The executable, `*.dll`, `*.so`, `*.dylib` and `compile_time.txt` from the publish folder | The same list |
| Windows archive | `actions/upload-artifact` zip at its default level 6 | 7-Zip Deflate zip at `-mx=9`, uploaded unchanged like the tar.xz files |
| Linux and macOS archive | `tar cvJf AssetRipper_<name>.tar.xz ...` (xz preset 6) | `tar cvJf AssetRipperRemastered_<name>.tar.xz ...`, the same command |
| Release | Created by hand on GitHub from the workflow artifacts | The same. An optional draft-release job exists but is off by default (see below). |

Because the archives keep the layout, people use a release the same way: extract it to a writable folder and run the executable. A console window opens, the web interface is served on `http://127.0.0.1:<random port>` and the default browser opens it (unless `--headless` is given; the other options are `--port`, `--log`, `--log-path`, `--local-web-file`, `--mcp-tools` and `--no-update-check`). The program writes `AssetRipper_<date>_<time>.log` (keeping the last five), `AssetRipper.Settings.json` when settings are saved and scratch files in `temp/` next to itself, and exports to `Ripped/` by default. The log reports the build type as "Published". On macOS the quarantine attribute has to be cleared first, as with AssetRipper.

All fork features are part of the executable and need no extra files: Static Mesh Separation, Script Content Level 3, Just Make It Compile, Restore Package Script References (its package index is embedded), Android APK + OBB import, Unity package export, export pause, resume and cancel, Unity 7 and CoreCLR support, the MCP server tools and the update check.

## Version

A Remastered build keeps AssetRipper's version and adds its own on top:

| Version | Value | Source |
|---|---|---|
| Assembly and file version | `2.0.0.0` | `VersionPrefix` in `Source/Directory.Build.props`, upstream's, unchanged |
| Informational (product) version | `2.0.0-remastered.1+<commit>` | `VersionPrefix`, then `-p:VersionSuffix`, then the commit hash the SDK adds |

So everything that reads or parses the assembly version keeps working, and the Remastered release is visible wherever the product version is shown:

| Where | What it shows |
|---|---|
| Log file | "AssetRipper Version: 2.0.0.0" as before, followed by a new line "AssetRipperRemastered Version: 2.0.0-remastered.1+&lt;commit&gt;" |
| Web interface | The page footer ends with "AssetRipperRemastered 2.0.0-remastered.1 (&lt;short commit&gt;)"; the tooltip has the full version |
| MCP | `get_version` still returns `2.0.0.0`, so clients that parse it keep working. The new `get_remastered_version` tool returns `2.0.0-remastered.1+<commit>` |
| Windows file properties | Product version `2.0.0-remastered.1+<commit>`, file version `2.0.0.0` |
| HTTP user agent | Unchanged (`AssetRipper.GUI.Free/2.0.0.0 ...`) |

The suffix always starts with `remastered`:

| Build | Suffix | Product version |
|---|---|---|
| Workflow on tag `v2.0.0-remastered.1` | `remastered.1` | `2.0.0-remastered.1+<commit>` |
| Workflow on tag `v2.0.0` | `remastered` | `2.0.0-remastered+<commit>` |
| Workflow started by hand on a branch | `remastered.ci.<run number>`, or the `version_suffix` input | `2.0.0-remastered.ci.42+<commit>` |
| `package-release.ps1` | `remastered.local`, or `-VersionSuffix` | `2.0.0-remastered.local+<commit>` |
| Any other build (`dotnet build`, Debug, tests) | none | `2.0.0+<commit>`, shown as "AssetRipperRemastered 2.0.0 (&lt;short commit&gt;)" |

A tag whose version does not start with the current `VersionPrefix` (for example `v1.0.0` while AssetRipper is at 2.0.0) fails the workflow, so a release can never claim the wrong AssetRipper version. After an upstream merge that changes `VersionPrefix`, the next tag follows it (`v2.1.0-remastered.1`).

## What was removed and why

The executable itself is only about 2% larger than upstream's built from the same commit with the same SDK; that is the fork's code and data. The bloat was in what a local publish folder contains and in how it was packed. Only changes that keep every feature were made:

| Change | Saving | Why it is safe |
|---|---|---|
| Pack only upstream's file list (executable, native library, `compile_time.txt`) | The local publish folder was 755 MiB: a 643 MB native PDB, 19 managed PDBs (1.4 MB), `appsettings*.json`, the staticwebassets manifest, and logs and a settings file from earlier runs | The archive never contained them upstream either. The executable loads none of them. |
| `-p:DebugType=none` | No PDB, `.dbg` or `.dSYM` is written, the build is faster, and the executable no longer embeds the absolute path of its PDB | A local build embedded the PDB path, which includes the builder's user name and folders. Exception stack traces in logs still name every method: Native AOT takes them from its own stack trace data, which this does not touch. Only native crash dumps can no longer be symbolicated. |
| `-p:SatelliteResourceLanguages=en` | Leaves out the Roslyn compiler message translations for 13 cultures that were compiled into the executable | The program runs with invariant globalization, so those translations are never loaded. AssetRipper's own interface languages are separate and all still work. |
| Windows zip packed by 7-Zip at `-mx=9` instead of `upload-artifact` | 3.7 MB for win-x64 (50,396,159 B to 46,735,288 B) | Still a standard Deflate zip with the same three files. |
| The embedded package script index is stored as Zstandard instead of gzip | 862,978 B to 199,334 B (0.66 MB) in the executable and in every archive | Zstandard is already in the executable for bundle decompression, so no library is added. The JSON inside is byte-for-byte the same; tests load it and round-trip it. |

Kept on purpose, although they would make the executable smaller:

| Not done | Possible saving | Why not |
|---|---|---|
| `StackTraceSupport=false` | 4 to 8 MB | Stack traces in logs would lose method names, which makes bug reports useless |
| `UseSystemResourceKeys=true` | 0.5 to 1 MB | Exception messages in logs would become resource keys |
| Folding identical method bodies | 1 to 2 MB | Stack traces can name the wrong method; differs from upstream |
| Packing or compressing the executable | About two thirds | Not supported for Native AOT; antivirus false positives; slower start |
| Removing Swagger, the embedded web libraries, capstone or the FSB5 tables | 0.7 to 8 MB each | Each one drops a feature: API documentation, the offline interface and mesh preview, IL2CPP analysis, FSB5 audio |
| Stripping the unused reference assemblies of Basic.Reference.Assemblies | About 1.2 MB compressed | Upstream code; removing embedded resources from it needs an ILC substitution that has not been verified and could break at runtime after an upstream change |

## Size results

Measured on win-x64 with the .NET SDK 11.0.101, the SDK upstream's CI uses. "Upstream, same commit" is upstream's CI build of the upstream commit last merged when this was measured (ff89de6ba). The table was measured before the MCP tools, Unity 7 support and the update check were added; the released executable is compared at the end of this section.

| Build | Executable | Archive |
|---|---|---|
| AssetRipperRemastered with these changes (`package-release.ps1`, zip level 9) | 140,357,120 B | 47,626,970 B |
| Upstream, same commit, packed by the same script at level 9 | 138,550,272 B | 46,647,500 B |
| Upstream, same commit, its CI artifact (`upload-artifact`, level 6) | 138,550,272 B | 48,902,366 B |
| AssetRipper 2.0.0 release (built with .NET 10, older code) | 130,120,704 B | 44,439,367 B |
| The fork's previous local publish (2.0.0+383846634) | 141,464,576 B | none; the publish folder held 29 files, 791,808,518 B |

- The executable measured here is 1,806,848 B (1.3%) larger than upstream's from the same commit and SDK. That is the fork's own code and data: Script Recovery, Android import, Unity package export, export controls, Static Mesh Separation and the package index.
- Compared with the fork's previous publish it is 1,107,456 B smaller: the Zstandard index saves 663,644 B and dropping the Roslyn translations about 0.45 MB, partly offset by the export controls added since.
- Packed the same way, the archive is 979,470 B (2.1%) larger than upstream's. `upload-artifact` did not reach that even with `compression-level: 9`: its first win-x64 zip from the workflow was 50,396,159 B, with 49,532,537 B of Deflate data for a 141,573,632 B executable where zlib at level 9 gives 47,488,725 B. The workflow therefore packs the Windows zip with 7-Zip (Deflate, `-mx=9`) and uploads it unchanged. The first run with 7-Zip gave a 46,735,288 B win-x64 zip for a 141,575,168 B executable, smaller than zlib's level 9 and 2,167,078 B smaller than upstream's own level 6 artifact of a smaller executable.
- The publish folder that goes into the archive now holds the executable, `capstone.dll`, `compile_time.txt` and three small JSON files that are left out (`appsettings.json`, `appsettings.Development.json`, the staticwebassets manifest). No symbol files are written.
- The Linux and macOS archives cannot be built on Windows. The workflow's runs gave 34.9 MB for linux-x64 (upstream's CI tar.xz for ff89de6ba is 33.7 MB).
- The released 2.0.0-remastered.1 executable (win-x64, 141,575,168 B, which also has the MCP tools, Unity 7 support and the update check) is 3,026,432 B (2.2%) larger than upstream's code at 65a540749 (the commit before f315c655a, the last one merged) built locally with upstream's own release settings (138,548,736 B). That build keeps the Roslyn message translations that the fork's release leaves out (about 0.45 MB), so the fork's own code and data are about 3.5 MB.

## Building a release on GitHub

The **Remastered Release** workflow (`.github/workflows/remastered-release.yml`) runs:

- when a tag starting with `v` is pushed, for example `git tag v2.0.0-remastered.1` followed by `git push origin v2.0.0-remastered.1`;
- when it is started by hand from the Actions tab (`workflow_dispatch`).

It has three jobs:

1. **version** reads `VersionPrefix` from `Source/Directory.Build.props` and works out the suffix as described under [Version](#version). It fails on a tag that does not match the AssetRipper version and on a suffix that is not `remastered` optionally followed by dot-separated letters, digits and hyphens.
2. **publish** builds the six platforms on the same runners as upstream and packs each archive itself (zip with 7-Zip on Windows, `tar.xz` elsewhere) and uploads it unchanged as a workflow artifact named after the file, for example `AssetRipperRemastered_win_x64.zip`. The macOS jobs are the slowest, at about 15 minutes each in upstream's runs.
3. **draft-release** is off by default. It runs only when the workflow is started by hand **on a tag** (choose the tag under "Use workflow from") with **draft_release** ticked. It downloads the six archives, checks that each one holds exactly its three files, and creates a **draft** GitHub release named after the tag, with a short header and GitHub's generated notes. It never publishes: the draft has to be reviewed and published by hand on GitHub. A tag push never runs it.

Inputs when started by hand:

| Input | Default | Meaning |
|---|---|---|
| `version_suffix` | empty | The suffix for a run on a branch, for example `remastered.2`. Empty means `remastered.ci.<run number>`. On a tag, the tag decides and this is ignored. |
| `draft_release` | `false` | Also create a draft release (only on a tag, see above) |

To publish a release by hand, as upstream does: push the tag, wait for the run, download the six artifacts from the run page, create a release for the tag with the same title as the tag, and attach the six files. A short header plus GitHub's generated notes is enough for the body.

The workflow does not run on every push to `main`: the six builds take a long time (the macOS jobs alone take about 15 minutes each), and archives are only needed for a release. Every push to `main` is still built and tested by `remastered-ci.yml`.

## Building a release locally

`Remastered/Tools/package-release.ps1` makes the same archive on a developer machine, for testing. It needs the .NET 11 SDK and runs in Windows PowerShell 5.1 or PowerShell 7:

```powershell
./Remastered/Tools/package-release.ps1                      # win-x64, suffix remastered.local
./Remastered/Tools/package-release.ps1 -Runtime win-arm64 -VersionSuffix remastered.2 -OutputDirectory ../release
```

It:

1. empties `<OutputDirectory>/<runtime>/publish` (default `Source/0Bins/RemasteredRelease`, which git ignores), so nothing from an earlier run can be packed;
2. runs `dotnet publish` on `AssetRipper.GUI.Free` with the same properties as the workflow;
3. writes `compile_time.txt` in the `date -u` format;
4. packs upstream's file list into `AssetRipperRemastered_<platform>.zip` (Deflate level 9, with the `tar.exe` that ships with Windows) or `.tar.xz`, refuses to pack symbol, JSON, log or XML files, checks the archive lists exactly the expected files, and prints its contents, sizes and SHA-256.

Native AOT cannot build for another operating system, so run it on Windows for the Windows archives, on Linux for Linux and on macOS for macOS. Do not run the executable from the publish folder used for packaging; extract the archive somewhere else instead.

## Verification

A win-x64 archive was built with `package-release.ps1` (suffix `remastered.local`; publish and packing took 2 minutes 55 seconds) and checked:

- **Contents.** Exactly `AssetRipper.GUI.Free.exe`, `capstone.dll` and `compile_time.txt`, flat, Deflate, entries marked as made on Unix, the same as AssetRipper 2.0.0's zip. `capstone.dll` is byte-identical to upstream's. No `.pdb`, JSON, log or nested file.
- **Executable.** Console subsystem and no signature, as upstream. Its version resource has company ds5678, file version 2.0.0.0 and product version `2.0.0-remastered.local+<commit>`. Its debug directory holds only the linker's POGO entry: there is no CodeView record, so no PDB path, and neither the builder's user name nor any of its folder names appears anywhere in the file (searched as ASCII and UTF-16). The package index is embedded as `.json.zst`; the Roslyn translations are gone (no `--satellite` inputs to the compiler); `--stacktracedata` is still passed.
- **Build warnings.** Only the known ones: SwaggerThemes (IL2026, IL3050) and SharpGLTF (IL2075). The new code adds no trim or AOT warning.
- **Launch.** The archive was extracted to an empty folder and the executable started with `--headless --port 0` and without `DOTNET_ROOT`. It was listening after 0.5 s and:
  - `GET /` returned 200, and the footer read "AssetRipperRemastered 2.0.0-remastered.local (23dfe53eb)";
  - MCP `tools/list` returned `get_version`, `is_premium_edition` and `get_remastered_version`; `get_version` returned `2.0.0.0`, `get_remastered_version` the full version and `is_premium_edition` false;
  - `GET /Export/Status` and `POST /Export/Pause`, `/Export/Resume` and `/Export/Cancel` returned the idle job status; `POST /Android/Validate` returned its report (here: file not found); `POST /Export/UnityPackage` with nothing loaded redirected to `/`;
  - `/openapi.json` listed all fork routes, and `/swagger/index.html`, `/Settings/Edit`, `/Commands` and `/Licenses` returned 200;
  - switching the language to German translated the interface;
  - the log had "AssetRipper Version: 2.0.0.0", "AssetRipper Build Type: Release Published", the compile time from `compile_time.txt` and "AssetRipperRemastered Version: 2.0.0-remastered.local+&lt;commit&gt;".
- **Tests.** `AssetRipper.Tests` (711 tests) and `AssetRipper.GUI.Web.Tests` (86 tests) passed.

The workflow's version step was run locally against these cases: `v2.0.0-remastered.1` gives `remastered.1`; `v2.0.0` gives `remastered`; `v2.0.0-remastered.1.hotfix-2` gives `remastered.1.hotfix-2`; a branch run gives `remastered.ci.<run number>` or the input; `v1.0.0`, `v2.0.0-beta`, the input `other` and an input containing shell characters fail.

## Tests

- `AssetRipper.Export.Tests/Release/ReleaseWorkflowTests`: the release matrix equals upstream's `publish.yml` matrix; the packed file list and the tar command equal upstream's apart from the name; the archives are named `AssetRipperRemastered_<name>`; the workflow and the local script pass the same publish properties and compression level; `draft_release` defaults to false and the only release command creates a draft.
- `AssetRipper.Export.Tests/ScriptRecovery/PackageScriptIndexCompressionTests`: the embedded index is Zstandard and no gzip copy is embedded; it loads and finds `com.unity.ugui`; a compressed index round-trips; the compression stream leaves its destination open.
- `AssetRipper.GUI.Web.Tests/RemasteredVersionTests`: parsing release, development and malformed versions; the current version matches the assembly version; `get_version` still returns a parsable version; `get_remastered_version` returns the full version and is an MCP tool; the footer shows the version.

## Limitations

- The six platform builds were run on GitHub from `main` before the first release and all passed, with exactly the three expected files in every archive. The draft-release job has not run yet; the first release was created from the workflow's archives by hand.
- The local zip is made by `tar.exe` (libarchive) and the workflow's by 7-Zip, while AssetRipper's come from `actions/upload-artifact`, so per-entry metadata (timestamps, the host system field, extra fields) differs between them. The format (Deflate; 7-Zip stores the 29-byte `compile_time.txt` uncompressed), the layout and the files are the same.
- Without symbol files, crashes inside native code cannot be symbolicated. Managed exception stack traces are unaffected.
- `package-release.ps1` builds only for the operating system it runs on.
