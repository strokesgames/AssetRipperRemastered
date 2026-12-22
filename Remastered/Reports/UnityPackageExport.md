# Export Unity Package

Export Unity Package writes the loaded game as a single `.unitypackage` file instead of a project folder. The package holds everything the normal Unity project export writes under `Assets/`, with the same GUIDs, the same `.meta` files and the same folder layout, so references between assets keep resolving when the package is imported into another Unity project.

The existing exports are unchanged. The feature adds a button, an HTTP endpoint and new classes; it has no setting because it only runs when asked for.

## Using it

### In the web interface

1. Load a game as usual.
2. On the Commands page, type or pick the destination folder in the export path box. The Create Subfolder checkbox works as for the other exports: when ticked, the package goes into a new `AssetRipper_export_<yyyyMMdd_HHmmss>` subfolder.
3. Click **Export Unity Package**.

The package is written as `<destination folder>/<name>.unitypackage`. Unlike Export Unity Project and Export Primary Content, this export never clears the destination folder, so its button never turns red for a folder that already has files. Only a package with the same name is replaced, and the app asks first. In `--headless` mode no dialog can be shown, so replacing counts as confirmed, exactly as deleting an existing folder does for the folder exports. Because nothing in the folder is deleted, the folder exports' refusal of folders named `Desktop`, `Documents` or `Downloads` does not apply here.

All export settings apply, because the package is made from a normal Unity project export.

### Over the HTTP API

```
POST /Export/UnityPackage
Content-Type: application/x-www-form-urlencoded

Path=<destination folder>&CreateSubfolder=false
```

The form fields are the same as for `POST /Export/UnityProject`:

| Field | Meaning |
|---|---|
| `Path` | The destination folder. If the field is missing, the response redirects to `/Commands`. If it is empty, nothing is exported. |
| `CreateSubfolder` | `true` adds the timestamped subfolder. Anything else, or a missing field, means no subfolder. |

The response is a `302` redirect to `/` once the export has finished (or was declined or skipped). Example with curl, which sends no `Origin` header and so passes the server's cross-site check:

```
curl -X POST --data-urlencode "Path=/home/me/exports" -d "CreateSubfolder=false" http://127.0.0.1:<port>/Export/UnityPackage
```

The route appears in the OpenAPI document with the other commands.

### Package name

The name is taken from the first of these that is available:

1. the `productName` of the game's PlayerSettings;
2. the name of the game's folder or executable, as detected when loading;
3. `ExportedProject`.

Characters that are invalid in file names on the running system, as well as colons, commas, square brackets and control characters, become `_`. Reserved Windows names such as `con` get a trailing `_`, leading and trailing spaces and trailing dots are removed, and the name is shortened to at most 100 characters and 200 UTF-8 bytes without splitting a character. The byte limit keeps the name, with its extension and the temporary suffix used while writing, within the 255-byte file name limit of Linux file systems.

## The package format

A `.unitypackage` is a gzip-compressed tar archive. The writer produces:

- One directory per asset or folder, named by its GUID: 32 lowercase hexadecimal digits read from its `.meta` file (or derived from its path when it has none, see below).
- In each asset directory:
  - `asset`: the file's bytes;
  - `asset.meta`: the `.meta` file's bytes, unchanged (byte order mark and line endings included);
  - `pathname`: the project-relative path in UTF-8 with forward slashes, for example `Assets/Textures/a.png`, with no byte order mark and no trailing newline.
- A folder directory holds only `asset.meta` and `pathname`.
- No entry for `Assets` itself.

Archive details:

- POSIX ustar entries, only regular files and directories. Entry names are `<guid>/`, `<guid>/asset`, `<guid>/asset.meta` and `<guid>/pathname`, always with forward slashes, and short enough for ustar.
- Entries are sorted by `pathname` (ordinal comparison), so every folder comes before its contents. The four entries of one GUID are written together in the order above.
- Every entry has modification time 0 (the Unix epoch), owner and group 0 with empty names, and mode `0644` for files or `0755` for directories. Together with the sorting this makes the output byte-for-byte identical for identical input, regardless of the order in which files were created.
- An empty package still contains the two zero records that end a tar archive.
- Compression uses `System.IO.Compression.GZipStream` and the archive uses `System.Formats.Tar`; no extra libraries are needed.

### Which files go in

Only the exported project's `Assets` folder is packed. For every file and folder below it:

| Case | Result |
|---|---|
| File with a `.meta` file that has a valid GUID | Packaged. |
| Folder with such a `.meta` file | Packaged without `asset`. |
| Folder without a `.meta` file | Not packaged. Unity creates the folder, with its own new `.meta` file, when it imports the files inside it. One summary line is logged. AssetRipper does not write folder `.meta` files, so this is the normal case. |
| File without a `.meta` file | Packaged with a GUID derived from its path (MD5 of a fixed prefix plus the path) and a minimal `.meta` file (`fileFormatVersion: 2` and the `guid` line), on which Unity fills in default import settings. Nothing can reference such a file by GUID, so no reference changes. The same path always gets the same GUID. One summary line is logged. |
| `.meta` file without a valid top-level `guid:` line (missing, wrong length, not hexadecimal, all zeros, or only indented) | The file is not packaged, with a warning. |
| Two paths with the same GUID | The path that sorts first is packaged; the other is skipped with a warning. |
| `.meta` file whose file or folder does not exist | Skipped with a warning. |

A GUID written in uppercase is accepted and its directory is named in lowercase; the `.meta` bytes themselves are never changed. Warnings are listed one by one up to 50, then counted.

### What a package cannot carry

- **ProjectSettings and Packages.** A `.unitypackage` only holds assets. The export logs the packages from the exported `Packages/manifest.json` that are not built-in modules (`com.unity.modules.*`), as `name@version`, so they can be installed in the target project before importing. Built-in modules are enabled in new projects by default. ProjectSettings (tags, layers, input axes, graphics settings and so on) are not transferred.
- **AuxiliaryFiles.** The game assemblies, the path ID map and the script recovery reports are written to the staging folder and deleted with it. Use Export Unity Project to keep them.

## Design

| Class | Project | Role |
|---|---|---|
| `UnityPackageWriter` | Export.UnityProjects, `UnityPackages/` | Packs the `Assets` folder of an exported project into a stream. It reads through the `FileSystem` abstraction, so it works on `LocalFileSystem` and on `VirtualFileSystem` in tests. Also exposes `ReadGuid` for `.meta` files. |
| `UnityPackageWriteResult`, `UnityPackageEntry`, `UnityPackageSkippedItem`, `UnityPackageSkipReason` | same | What was packaged and what was left out, and why. |
| `UnityPackageExporter` | same | Runs the whole export on the local disk: staging, packing, replacing, cleanup. Chooses the package name and lists the packages to install. |
| `UnityPackageExport` | GUI.Web | Builds the package path, asks before replacing an existing package, and calls the exporter. |
| `UnityPackageCommands` | GUI.Web, `Pages/` | Maps `POST /Export/UnityPackage` and parses its form. |
| `UnityPackageExportForm` | GUI.Web, `Pages/` | Writes the button on the Commands page. |

Upstream files have minimal edits: one `GameFileLoader.ExportUnityPackage` method that hands the loaded game and export handler to `UnityPackageExport`, one line in `WebApplicationLauncher` that maps the route, one line in `CommandsPage` that writes the button, and two strings in `Localizations/en_US.json` (`export_unity_package`, `export_unity_package_replace_user_confirmation`). `commands_page.js` is unchanged: the new form reuses the page's existing `export_path` and `create_subfolder` fields.

Export flow:

1. The package path is `<destination>/<name>.unitypackage`, made absolute. If a folder has that path, the export stops with an error. If a file has that path, confirmation is requested; declining stops the export without touching anything.
2. A staging folder `AssetRipper_staging_<8 hex digits>` is created inside the destination folder. Keeping it beside the package keeps the intermediate project on the destination drive; the system temp folder is never used.
3. The normal `ExportHandler.Export` writes the Unity project into the staging folder, with every processor and post-exporter as in a folder export.
4. `UnityPackageWriter` packs `ExportedProject/Assets` into `<name>.unitypackage.<8 hex digits>.tmp` next to the package.
5. The temporary file is renamed over the package (`File.Move` with overwrite). The rename happens within one folder, so an existing package is replaced in one step and is never left half written.
6. The temporary file (if still there) and the staging folder are deleted in a `finally` block, so they are removed when the export fails too. A cleanup failure is logged as a warning and never hides the export's own exception. The 8 hex digits are chosen so that neither path exists beforehand, so the cleanup never deletes anything the export did not create.

The export runs synchronously inside the request, like the other exports.

## Limitations

- **Files without a `.meta` file get derived GUIDs.** The script export writes `.meta` files only for scripts that have a MonoScript asset, so interfaces, plain helper classes, `AssemblyInfo.cs` and the `.asmdef` assembly definitions have none, and neither do StreamingAssets copied from the game. They are packaged with a GUID derived from their path, as described above, so the packaged scripts compile and keep their assembly layout. A real GUID from a `.meta` file always wins if a derived GUID would collide with it.
- **References to assets outside the project** (engine resources, package assets, or assets AssetRipper did not export) are kept exactly as in the folder export. Package references resolve once the listed packages are installed.
- Folder GUIDs are not preserved because AssetRipper does not produce folder `.meta` files.
- No `preview.png` thumbnails are written; Unity does not need them.
- The export needs free space on the destination drive for the staged project and the package at the same time.

## Tests

`Source/AssetRipper.Export.Tests/UnityPackages`:

- `UnityPackageWriterTests` (on `VirtualFileSystem`, read back with `TarReader`): the exact entry list and order; exact `pathname` bytes; unchanged `asset` and `asset.meta` bytes, including a `.meta` file with a byte order mark and CRLF line endings; folders with `asset.meta` and `pathname` only; folders without `.meta` left out while their files are kept; gzip magic, ustar format, entry types, fixed timestamps, owners and modes, lowercase GUID directory names; byte-identical output for the same project built in a different order; files without `.meta` skipped with no generated GUID; five kinds of invalid `.meta` files; orphan `.meta` files; duplicate GUIDs; `ProjectSettings`, `Packages`, root files, an `AssetsBackup` sibling and an `Assets.meta` excluded; nested folders with spaces and non-Latin names; a project without `Assets`; an empty package; the destination stream left open; `ReadGuid` case handling and indented keys.
- `UnityPackageEndToEndTests`: exports a small in-memory game (two materials, one a variant of the other, a mesh and a scriptable object in nested folders with accented names) through `ExportHandler` into a `VirtualFileSystem`, packs it and checks that every `.meta` GUID of the export is in the package with the same path, `.meta` bytes and file bytes, and that every GUID referenced inside the packaged assets resolves to a packaged asset, including the variant's reference to its parent.
- `UnityPackageExporterTests` (on disk, in a temporary folder): package name sanitizing and shortening, the PlayerSettings product name, the default name; a successful export leaves only the package, with the staging folder created beside it and removed afterwards; an existing package is replaced; a failing export keeps the old package and removes the staging folder, both when the project export fails and when packing fails after the temporary file was created; the list of packages to install.

`Source/AssetRipper.GUI.Web.Tests/UnityPackageExportTests.cs`: the button form posts `Path` and `CreateSubfolder` to `/Export/UnityPackage` and is never styled as destructive; the strings are localized; the route accepts `POST`; the subfolder name matches the other exports; a request without `Path` returns to `/Commands`; a request without a loaded game writes nothing; a new package is written without a question; a declined replacement keeps the old package; a confirmed or headless replacement writes the new one; a folder with the package's name stops the export; an empty destination is rejected.

The 2022.3.62f3 Mono corpus build was also exported to a package with default settings: 144 assets in 576 entries, every GUID directory matches its `.meta` file, 79 of the 86 referenced GUIDs resolve inside the package, 2 are built-in resources, and the remaining 5 are TextMeshPro font atlas textures referenced from the font assets and their materials. The same atlas reference is also unresolved in an earlier folder export of that build, so the package matches the folder export here. These empty atlases have since become native textures ([details](ScriptRecovery_KnownLimitations.md#empty-font-atlases)), and all references in a folder export of that build resolve. GNU tar and Python's `tarfile` read the package without complaint.

## Checking it in Unity

1. Export a game with Export Unity Package, and the same game with Export Unity Project for comparison.
2. Create an empty project with the same Unity version as the folder export's `ProjectSettings/ProjectVersion.txt`. Install the packages the export log lists.
3. Import the package with Assets > Import Package > Custom Package. The import window should list the same files as the folder export's `Assets` folder, minus the skipped files named in the log.
4. Check that scenes, prefabs and materials open without missing references that the folder export does not also have, and that a few asset GUIDs in the imported `.meta` files match the package's directory names.
5. Import the package a second time: Unity should report nothing new to import, which shows the GUIDs were kept.

## Validation with Unity

The 6000.0.79f1 Mono corpus build was exported twice from the same loaded game, once with Export Unity Package and once with Export Unity Project, and the package was then imported into a new, empty Unity 6000.0.79f1 project in batchmode (`-importPackage`):

| Check | Result |
|---|---|
| Files under the folder export's `Assets/` vs package entries | 159 and 159; none missing, none extra |
| Content of each packaged file vs the folder export (random per-run GUIDs normalized) | 0 differences |
| Files that had no `.meta` file and got a derived GUID | 3 (`IInteractable.cs`, `CodeEvent.cs`, `AssemblyInfo.cs`) |
| After import: entries present at their `pathname` | 159 of 159 |
| After import: `.meta` GUID equal to the package's GUID | 159 of 159 |
| After import: file bytes equal to the package's `asset` | 159 of 159 |
| Import errors / script compile errors in the Unity log | 0 / 0 |

Without the derived GUIDs, the three scripts above would have been left out and the packaged scripts that use `IInteractable` would not have compiled. The button was also used from the Commands page in a browser; the staging folder was removed afterwards and only the package was left.
