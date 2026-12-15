# Android APK + OBB Import

Large Android games often ship as an APK plus APK expansion files (OBB). Unity's "Split Application Binary" option puts most of the player data into the main OBB, and a publisher can add a patch OBB later. This feature loads an APK together with its optional main and patch OBB files as one game. It checks and pairs the files first, so mistakes such as an OBB from another game show up before anything is loaded.

OBB files are never required. Loading a single APK, or any other file or folder, with Load File, Load Folder or `POST /LoadFile` works exactly as before.

## Using it in the GUI

On the Commands page, before anything is loaded, the "Android Game (APK + OBB)" section sits below the usual load box.

1. Enter the APK path, or click **Select File** to use the native file picker (shown when the platform supports native dialogs). Paths copied with surrounding quotes, as Windows "Copy as path" produces, are accepted.
2. Optionally click **Add OBB** once per OBB file, then enter its path or click **Select File** on that row. **Remove** deletes a row. The order of the rows does not matter.
3. A table shows the result of every check as soon as a path changes: the role of each file (APK, Main OBB, Patch OBB or Unassigned), its package name, version code and status (OK, Warning or Error) with the messages that explain it.
4. **Load** is enabled when no file has an error. It loads the files as one game and returns to the home page, like the other load commands.

## HTTP API

Both endpoints take `application/x-www-form-urlencoded` data with one `Apk` field and any number of `Obb` fields. Blank `Obb` values are ignored. Both appear in the OpenAPI document (`/openapi.json`) with their schemas.

`POST /Android/Validate` checks the files and returns the report as JSON:

```json
{
  "canLoad": true,
  "files": [
    {
      "path": "/games/game.apk", "fileName": "game.apk", "kind": "apk", "role": null,
      "packageName": "com.example.game", "versionCode": 45, "versionName": "1.4.0",
      "followsNamingConvention": false, "status": "ok", "messages": []
    },
    {
      "path": "/games/main.40.com.example.game.obb", "fileName": "main.40.com.example.game.obb", "kind": "obb", "role": "main",
      "packageName": "com.example.game", "versionCode": 40, "versionName": null,
      "followsNamingConvention": true, "status": "warning",
      "messages": [ { "severity": "warning", "code": "VersionCodeMismatch", "text": "The OBB version code 40 differs from ..." } ]
    }
  ],
  "loadOrder": [ "/games/game.apk", "/games/main.40.com.example.game.obb" ]
}
```

- `files` lists the APK first, then the OBB files in the order they were sent. Paths are made absolute.
- `kind` is `apk` or `obb`; `role` is `main`, `patch` or null; `status` is `ok`, `warning` or `error`.
- `code` is a stable identifier (the `AndroidImportIssueCode` names listed below); `text` is the message in the current interface language.
- `loadOrder` is empty when `canLoad` is false.

`POST /Android/Load` validates again, so the files are checked as they are at that moment. If any file has an error it answers `400 Bad Request` with the same JSON report and loads nothing. Otherwise it loads the files and answers `302 Found` with a redirect to `/`.

Example:

```
curl -X POST http://127.0.0.1:<port>/Android/Validate \
  --data-urlencode "Apk=/games/game.apk" \
  --data-urlencode "Obb=/games/main.40.com.example.game.obb" \
  --data-urlencode "Obb=/games/patch.45.com.example.game.obb"
```

## Validation rules

Google Play names expansion files `[main|patch].<versionCode>.<packageName>.obb`. The rules build on that convention.

| Check | Severity | Code |
|---|---|---|
| No APK path was given | Error | `ApkNotSpecified` |
| The file does not exist | Error | `FileNotFound` |
| The extension is not exactly `.apk` (APK) or `.obb` (OBB). The loader picks files to unpack by their exact, lowercase extension, so any other spelling would not be unpacked | Error | `UnsupportedExtension` |
| The file is not a zip archive, or the archive cannot be read | Error | `NotAZipArchive`, `ArchiveUnreadable` |
| The archive has no `assets/bin/Data/` entries | Error | `MissingUnityData` |
| The APK has neither `META-INF/` nor `lib/` at its root, so the loader would not recognize it as an APK | Error | `NotRecognizedAsApk` |
| An OBB has `META-INF/` or `lib/` at its root, so the loader would treat it as a second APK | Error | `ObbLooksLikeApk` |
| The APK has no `AndroidManifest.xml`, or it cannot be read or has no package name. OBB package names and version codes are then not compared with the APK | Warning | `ManifestMissing`, `ManifestUnreadable` |
| The OBB package name differs from the APK package name. Without an APK package name, a main and a patch OBB with different package names are an error | Error | `PackageMismatch` |
| The OBB version code differs from the APK version code. A main OBB often keeps an older version code while only the APK and the patch are updated | Warning | `VersionCodeMismatch` |
| A patch OBB without a main OBB | Warning | `PatchWithoutMain` |
| A file with a nonstandard name whose contents are a valid Unity OBB takes the main role if it is free, otherwise the patch role | Warning | `NonStandardObbName` |
| A nonstandard name when both roles are taken | Error | `NoFreeRole` |
| A second file with the same role | Error | `DuplicateRole` |
| The same file given twice, including the APK given as an OBB | Error | `DuplicateFile` |

Files with conventional names claim their roles first, so a nonstandard name cannot take a role that a properly named file needs, whatever order the files were added in.

## Design

The feature is split into a loader change, a validator and a user interface; the validator is optional for the loader.

### Loader

- `PlatformChecker.CheckAndroid` used to accept one OBB folder and threw "2 Android obb game stuctures has been found" for a second one. It now passes every OBB folder it finds, in the order of the paths, to `AndroidGameStructure`.
- `AndroidGameStructure` takes the OBB folders lowest precedence first. Its `DataPaths` are the APK data folder followed by the OBB data folders, highest precedence first: `[apk, patch, main]`. Dependencies and resources are resolved by searching `DataPaths` in order, so the patch wins those lookups.
- The structure collects the primary game files of every data folder into one set keyed by file name, and it keeps every copy. Two OBB files that both hold `level1` would therefore load two collections with the same name. After collection, `AndroidObbOverlay` keeps only the copy from the OBB with the highest precedence and logs every file it skips, plus a summary of the precedence order. Files from the APK are never removed, which keeps the earlier behavior of an APK with one OBB.
- The structure only sees unpacked temporary folders, so the file names are gone by the time precedence is decided. `GameStructure.Load` therefore calls `AndroidObbLoadOrder.Arrange` before unpacking. It moves files named `main.*.obb` before files named `patch.*.obb`, only among the positions those files already hold, so a patch overrides its main file whatever order a file dialog returned them in. With fewer than two conventionally named OBB files the list is returned unchanged.
- With no OBB, or with one, the code path produces the same data paths and the same collected files as before; the overlay does nothing with fewer than two OBB folders.

This matches Google's APK expansion zip library, where entries of the patch file replace entries of the main file with the same name.

### Validator

All of it is in `AssetRipper.Import/Platforms/Android`:

- `ObbFileName` parses the naming convention: exact lowercase `main.` or `patch.` prefix and `.obb` extension, a decimal version code that fits in 32 bits, and a package name of at least two segments, each starting with an ASCII letter followed by letters, digits or underscores.
- `AndroidBinaryXmlReader` reads Android binary XML (AXML): the chunk headers, the string pool in UTF-8 or UTF-16 (including the two-unit length forms for long strings), the resource map and the first start element with its attributes. Every offset and length is checked against the input, so malformed or truncated input returns a failure message and never throws.
- `AndroidManifestInfo` takes `package`, `android:versionCode` and `android:versionName` from the root `manifest` element. Android attributes are matched by resource id first (shrinking tools may blank the names) and by name and namespace otherwise. The version code is read from integer values and from strings.
- `AndroidArchiveInspector` opens a file the same way the loader does (zip signature check, then SharpCompress), lists only the central directory and reads only the manifest entry, capped at 4 MiB. Even multi-gigabyte OBB files are checked quickly, and no file is unpacked.
- `ApkObbPairing` applies the rules above to the collected facts (`AndroidArchiveInfo`) and returns an `ApkObbPairingResult` with one report per file and the load order: APK, main, patch.

### User interface

- `Pages/AndroidImport/AndroidImportApi.cs` maps both endpoints and the section script with one call from `WebApplicationLauncher`. JSON goes through the source-generated `AppJsonSerializerContext`, which keeps the code NativeAOT compatible.
- `AndroidImportReportFactory` turns the result into the JSON records and formats the messages from `Localizations/en_US.json`, where all new text lives (`android_import_*` keys).
- `AndroidImportSection` writes the section as a Vue template. `StaticContent/js/android_import.js` holds its state and handlers as a mixin that `commands_page.js` includes, so the page still has one Vue application. Only the newest validation answer is shown, and Load stays disabled while a check is pending. The Load button posts a normal form, like the other load commands.

## Limitations

- Only the main and the patch OBB are supported: at most one of each. The loader itself accepts any number of OBB folders, with later ones overriding earlier ones.
- An OBB must contain `assets/bin/Data/` to be paired. Expansion files that only hold asset bundles or streaming assets can still be loaded with Load File and multiple selection; they are then loaded as loose files, as before.
- Streaming assets inside OBB files are not collected, as before; only the `assets/bin/Data` folders are used.
- Precedence works file by file within `assets/bin/Data`. If the patch holds a compressed `data.unity3d` while the main OBB holds loose files, or the other way around, both are loaded.
- Split APKs (`base.apk` plus configuration and asset pack APKs), `.xapk` and `.apks` bundles are not part of this workflow; `.xapk` and `.apks` files can still be loaded with Load File as before.
- The build GUID that Unity uses to match an OBB to its APK is not checked, because the files where it is stored vary between Unity versions. Package name and version code are checked instead.
- Validation messages are localized through `en_US.json`; other languages fall back to English until they are translated. The `{0}` detail of `ManifestUnreadable` and `ArchiveUnreadable` is technical text from the parser or the zip library and stays in English.

## Tests

`AssetRipper.Export.Tests/AndroidImport` (TUnit, namespace `AssetRipper.Export.Tests.AndroidImport`):

- `ObbFileNameTests`: valid names and edge cases such as signs, overflow, single-segment packages, wrong case and extra extensions.
- `AndroidManifestInfoTests`: synthetic manifests built byte by byte by `BinaryXmlBuilder` and `ManifestBuilder`. They cover UTF-8 and UTF-16 pools, the version code as decimal, hexadecimal and string values, blanked attribute names, a missing resource map, a missing package, long strings, non-ASCII text, a wrong root element and text XML. Robustness is checked by truncating at every length, corrupting every byte, feeding 2000 random inputs and using overflowing chunk sizes and string counts; none may throw.
- `ApkObbPairingTests`: every rule in the table above, using facts instead of archives.
- `AndroidArchiveInspectorTests`: real zip files in a `VirtualFileSystem`: APK and OBB facts, Windows separators in entry names, a garbage manifest, missing and non-zip files, a damaged archive, and `ApkObbPairing.Validate` end to end.
- `AndroidObbStructureTests`: platform detection and file collection on unpacked folders for APK alone, APK + main, and APK + main + patch, including patch-over-main precedence for game files, resources and dependencies. Also checked: APK files are never removed, the single-OBB behavior is unchanged, and two OBB folders without an APK no longer throw.
- `AndroidObbLoadOrderTests`: the name-based ordering, and `GameStructure.Load` on zip files selected patch-first, which must still let the patch override the main file. The same call with an APK alone, and with an APK and one OBB, must collect exactly the files it collected before.

`AssetRipper.GUI.Web.Tests/AndroidImportApiTests`: the JSON contract of `POST /Android/Validate` (property names, values, content type, blank fields, the error case and a request without form data). Also covered: every issue code has its own message, messages include their arguments, the Commands page keeps its existing load controls and adds the section, the section script loads before `commands_page.js`, and both scripts are embedded.

## Manual verification with a real game

The automated tests use synthetic archives. To verify with a real build:

1. In a Unity project, enable Player Settings > Publishing Settings > Split Application Binary and build an Android APK. Unity writes `<name>.apk` and `<name>.main.obb`. Rename the OBB to `main.<versionCode>.<packageName>.obb`, or keep the Unity name to exercise the nonstandard-name path.
2. For a patch, copy the main OBB, replace one scene file under `assets/bin/Data/` with the same file from a build with a visible change (for example a renamed GameObject), and name it `patch.<versionCode>.<packageName>.obb`.
3. In the GUI, choose the APK, add the patch and then the main OBB, and check the table: roles, package, version codes and any warnings.
4. Load, then check the log: one "Android obb game structure has been found" line per OBB, one "is overridden by the higher-priority obb copy" line per replaced file, and the precedence summary. Browse the scene and confirm that the patched content is shown.
5. Export the Unity project and import it into the same Unity version; the scene from the patch must be the one exported.
6. Regression: load the APK alone, the APK with one OBB, and the same files through Load File with multiple selection. The first two must give the same export as the previous build.

## Validation with a real split build

The corpus project was built with Unity 6000.0.79f1 as an IL2CPP ARM64 APK with Split Application Binary enabled. Unity put 19 of the 74 data files in the APK and the other 55 in `RecoveryCorpus.main.obb`; the same project built without splitting has all 74 in one APK. Each scenario was loaded over the HTTP API and exported:

| Scenario | Validation | Result |
|---|---|---|
| Split APK + `RecoveryCorpus.main.obb` (Unity's own name) | APK and main OBB; warning for the nonstandard name | Same exported project as the unsplit APK |
| Split APK + `main.1.<package>.obb` (the Google naming convention) | APK and main OBB, no messages | Same exported project as the unsplit APK |
| Split APK + main + patch (the 55 files split 40/18 with 3 in both, patch selected first) | Patch and main roles assigned, loaded main then patch | Same exported project as the unsplit APK; precedence logged |
| Split APK alone | Loads; no OBB required | Partial project (the scenes and assets that live in the OBB are absent), as expected |
| OBB named for another package | Error: package mismatch | Refused with 400, nothing loaded |
| Two main OBBs | Error: duplicate role | Refused with 400, nothing loaded |

"Same exported project" means identical after normalizing what differs on every export run: AssetRipper gives most exported assets a new random GUID each time, the generated IL2CPP stub assemblies have new MVIDs, and `timeCreated` changes. Two exports of byte-identical inputs show the same residue, so it is not caused by the OBB handling. The Commands page section was also exercised in a browser: the table shows each file's role, package, version code and status as paths are entered, and Load opens the game.
