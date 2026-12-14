# Changelog

Changes in AssetRipperRemastered on top of upstream AssetRipper. Upstream's own changes come in through regular merges and are not repeated here.

## Unreleased

### Added

- **Android APK + OBB import.** The Commands page has a new "Android Game (APK + OBB)" section: pick the APK, optionally add its main and patch OBB files, and load them together as one game. Each file is checked as you add it (package name, version code, expansion file naming, archive contents) and problems are shown before loading. Also available over HTTP as `POST /Android/Validate` and `POST /Android/Load`. See [AndroidApkObbImport.md](Remastered/Reports/AndroidApkObbImport.md).

### Fixed

- Loading an APK with both a main and a patch OBB no longer fails with "2 Android obb game stuctures has been found". Files in the patch OBB now override the same files in the main OBB. Loading an APK on its own or with one OBB is unchanged.
