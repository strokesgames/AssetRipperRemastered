# Contributing to AssetRipperRemastered

Thanks for helping. AssetRipperRemastered is a fork of [AssetRipper](https://github.com/AssetRipper/AssetRipper) whose main goal is to stay up to date: upstream improvements are merged in regularly, and fixes ship sooner. Contributions should keep that easy.

The repository is private for now. To get access, report a problem or suggest something, email **rtxgorillagames@gmail.com**.

## Before you start

- **Fork-specific work belongs here.** That covers new export features, fixes found on real games, and support for newer Unity versions.
- **General AssetRipper bugs can go upstream too.** If a fix is not specific to this fork, consider also sending it to [AssetRipper](https://github.com/AssetRipper/AssetRipper/blob/master/.github/CONTRIBUTING.md), under their contributor license agreement. It reaches everyone, and our next merge picks it up.
- **Do not contact the AssetRipper maintainers** about problems in this fork.

## Pull requests

- **Your work, under our license.** Your submission must be your own work. By contributing, you agree to license it under the [GNU General Public License v3.0](../LICENSE.md), the project's license.
- **Follow the existing style.** Match the layout and naming conventions used elsewhere; the repository's `.editorconfig` defines the formatting. Prefer small, focused classes, and add a feature as a new class rather than growing an existing one.
- **Keep upstream merges easy:**
  - put new code in new files where you can;
  - keep edits to upstream files small;
  - never reformat upstream code you did not change;
  - leave the upstream rules at the top of `.gitignore` as they are.
- **Do not change default behavior.** With all of the fork's settings turned off, exports must stay identical to upstream AssetRipper's. New behavior goes behind a setting.
- **Test it.** Every fix and feature needs a test, and the full test suite must pass. For export changes, say which Unity versions and scripting backends (Mono, IL2CPP) you tried.
- **One topic per pull request,** with a description of what changed and why. Unless a change is a small bug fix, it gets a code review, and you'll be asked to address the feedback before it is merged.

## Building and testing

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download) (**11.0.101 or newer**).

```
dotnet build Source/AssetRipper.GUI.Free/AssetRipper.GUI.Free.csproj -c Release
dotnet test
```

Run the whole suite (`dotnet test` from the repository root) before opening a pull request; use `--project` to run a single test project. Tests use [TUnit](https://tunit.dev/), like upstream. Some tests are marked `[Explicit]` because they need large external inputs, such as Unity builds or the Unity package cache. They only run when selected on purpose, and the attribute on each one says what it needs.

## Text and translations

Add new interface text to `Localizations/en_US.json`. Translations of upstream text come from [AssetRipper's translation project](https://weblate.samboy.dev/engage/assetripper/) whenever upstream is merged. Text that exists only in this fork is English for now.

## Reporting problems

Search the existing issues first, then include:

- **the log file:** `AssetRipper_<timestamp>.log`, in the same folder as the executable;
- **the recovery report**, if you used Script Content Level 3, Just Make It Compile or Restore Package Script References. It is `AuxiliaryFiles/ScriptRecovery/ScriptRecoveryReport.md` in the export folder;
- the game's Unity version and scripting backend, and the AssetRipper settings you used;
- what you expected, what happened, and the exact error text, for example Unity's compile errors after import.

Never attach game files or exported game assets to an issue or email. Share them only if you have the right to, and only on request. Use AssetRipperRemastered only on games you made or have the right to analyze.
