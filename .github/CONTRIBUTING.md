# Contributing to AssetRipperRemastered

Thanks for helping. AssetRipperRemastered is a fork of [AssetRipper](https://github.com/AssetRipper/AssetRipper) whose main goal is to stay up to date: upstream improvements are merged in regularly, and fixes ship sooner. Its extra recovery features come second. Contributions should keep upstream merges easy.

## What belongs here and what belongs upstream

- **Here:** problems with the fork's own features (Static Mesh Separation, Script Content Level 3, Just Make It Compile, Restore Package Script References, Android APK + OBB import, Unity package export, export pause, resume and cancel, Unity 7 and CoreCLR support, the MCP tools, the update check), fixes found on real games, and support for newer Unity versions.
- **Upstream too:** a general AssetRipper bug that also happens in [official AssetRipper](https://github.com/AssetRipper/AssetRipper/releases) is welcome here, but please consider also reporting or fixing it [upstream](https://github.com/AssetRipper/AssetRipper/blob/master/.github/CONTRIBUTING.md), under their contributor license agreement. A fix there reaches everyone, and the next merge brings it here.
- **Not upstream:** please don't report problems with this fork to the AssetRipper maintainers.

## Reporting a bug

[Open an issue](https://github.com/strokesgames/AssetRipperRemastered/issues/new/choose) with the bug report form, after searching the existing issues. Include:

- **the AssetRipperRemastered version**, shown at the bottom of every page (for example "AssetRipperRemastered 2.0.0-remastered.1") and in the log ("AssetRipperRemastered Version: ...");
- **your operating system** and which archive you used, or whether you built from source;
- **the game's Unity version** and scripting backend (Mono, IL2CPP or CoreCLR);
- **whether it also happens in official AssetRipper**, if you can check;
- **which Remastered feature or setting is involved**, if any;
- **the steps** that lead to the problem, what you expected and what happened, with the exact error text (for example Unity's compile errors after importing an export);
- **the log file:** `AssetRipper_<date>_<time>.log`, next to the executable;
- **the recovery report**, if you used Script Content Level 3, Just Make It Compile or Restore Package Script References: `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` in the export folder.

Never attach game files or exported game assets to an issue or an email. If a problem can only be reproduced with a particular game, name the game and its version instead. Use AssetRipperRemastered only on games you made or have the right to analyze.

Security problems are not reported in public issues; see [SECURITY.md](../SECURITY.md).

## Pull requests

- **Your work, under the project's license.** Your submission must be your own work. By contributing, you agree to license it under the [GNU General Public License v3.0](../LICENSE.md).
- **One topic per pull request,** with a description of what changed and why. Say which Unity versions and scripting backends you tried for export changes. Pull requests go into `main`. Unless a change is a small bug fix, it gets a code review, and you'll be asked to address the feedback before it is merged.
- **Keep upstream merges easy:**
  - put new code in new files, and add a feature as a new class rather than growing an existing one;
  - keep edits to upstream files as small as possible;
  - never reformat, re-sort or re-encode upstream code you did not change, and keep each file's encoding and line endings;
  - leave upstream's workflows and the upstream rules at the top of `.gitignore` as they are; add new rules below the AssetRipperRemastered header.
- **Keep default behavior.** New behavior goes behind a setting that is off by default. With all of the fork's settings off, exports must stay identical to upstream AssetRipper's.
- **Test it.** Every fix and feature needs a TUnit test, and the whole test suite must pass.

### Code style

The repository's `Source/.editorconfig` is the baseline. In short:

- tabs for indentation, braces on their own lines (also around one-line bodies), file-scoped namespaces that match the folder;
- explicit types instead of `var`, with target-typed `new()` and collection expressions;
- explicit accessibility; classes are `sealed` or `static`, and `internal` unless they need to be public;
- private fields in camelCase without a prefix, constants and static readonly fields in PascalCase;
- `is null` and `is not null`;
- always pass an ordinal comparison (`StringComparison.Ordinal`, `StringComparer.Ordinal` or the `OrdinalIgnoreCase` variants); the build reports non-ordinal string comparisons as errors (CA1309);
- XML documentation on every type and most members, and comments that explain why rather than what;
- code must stay compatible with Native AOT and trimming;
- log through AssetRipper's `Logger`, never `Console`. An optional feature catches its own failures and logs them, so the export still completes.

### Tests

Tests use [TUnit](https://tunit.dev/), like upstream. Test methods are `public async Task`, and every assertion is awaited (`await Assert.That(x).IsEqualTo(y)`). TUnit runs tests in parallel, so a test that changes global state (settings, environment variables, static caches) needs `[NotInParallel]` with a shared key, and must restore what it changed. Fork feature tests live in a folder and namespace named after the feature, for example `Source/AssetRipper.Export.Tests/StaticMeshes`.

Some tests are marked `[Explicit]` because they need large external inputs, such as Unity builds or the Unity package cache. They only run when selected on purpose; without their inputs they are skipped, and the skip message says what each one needs.

## Building and testing

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) (**11.0.101 or newer**). Run these from the repository root:

```
dotnet build Source/AssetRipper.GUI.Free/AssetRipper.GUI.Free.csproj -c Debug
dotnet test
dotnet test --project Source/AssetRipper.Export.Tests/AssetRipper.Export.Tests.csproj
```

`dotnet test` runs every test project; `--project` runs one. Run `dotnet test` from the repository root: the root `global.json` selects the Microsoft Testing Platform runner that TUnit needs. Run the whole suite before opening a pull request. The same build and tests run on GitHub Actions for every push and pull request to `main` ([remastered-ci.yml](workflows/remastered-ci.yml)).

## Text and translations

Add new interface text only to `Localizations/en_US.json`. Translations of upstream text come from [AssetRipper's translation project](https://weblate.samboy.dev/engage/assetripper/) whenever upstream is merged. Text that exists only in this fork is English for now; other languages fall back to English.

New settings also need their label and description in `en_US.json`. The settings page code (`SettingsPage.g.cs`) is generated by `AssetRipper.GUI.SourceGenerator`; regenerate it instead of editing it by hand.

## Releases

Releases are tagged `v<AssetRipper version>-remastered.<n>`, for example `v2.0.0-remastered.1` for the first release built on AssetRipper 2.0.0. The number starts again at 1 when an upstream merge changes the AssetRipper version (`v2.1.0-remastered.1`).

Pushing a tag runs the **Remastered Release** workflow ([remastered-release.yml](workflows/remastered-release.yml)), which builds the six archives (Windows, Linux and macOS, x64 and ARM64) the same way upstream builds its releases and uploads them as workflow artifacts. It never publishes a release by itself: the release is created on GitHub by hand from those archives. Details are in [ReleaseBuild.md](../Remastered/Reports/ReleaseBuild.md). Every release is listed in [CHANGELOG.md](../CHANGELOG.md), with release notes in [Remastered/ReleaseNotes](../Remastered/ReleaseNotes).

## Keeping up with upstream

This repository keeps AssetRipper's full history, so upstream changes merge normally into `main`:

```
git remote add upstream https://github.com/AssetRipper/AssetRipper.git
git fetch upstream
git merge upstream/master
```

After a merge, the whole test suite must pass, and files the fork edits must keep upstream's encoding and line endings.
