# Script Recovery work: baseline (before any change)

> Historical record from 2026-10-11. It describes the repository before Script Content Level 3, Just Make It Compile and Restore Package Script References were written, on AssetRipper 2.0.0 with .NET 10 and NUnit. Commands, test counts and file references are from that date and are not kept up to date.

Recorded 2026-10-11, before implementing Level 3 improvements, "Just Make It Compile" and "Restore Package Script References".

## Repository

| Item | Value |
|---|---|
| Location | This repository (`AssetRipper`) |
| Upstream commit (HEAD) | `beeb50ee1c223e856c860caa338e5309404956a3` (2026-10-08, "Update NAudio.Core to 3.1.0"), AssetRipper 2.0.0 |
| Baseline working tree | git tree object `3825b7c28e58ce893dfd539a99374197ed5d349d` (HEAD + the custom changes below, written with a separate index file; no refs or commits were created) |
| Custom modifications present (uncommitted) | Static Mesh Separation: `Source/AssetRipper.Processing/StaticMeshes/` (new), `Source/AssetRipper.Tests/StaticMeshes/` (new), `Source/AssetRipper.GUI.Web.Tests/SettingsPageTests.cs` (new), and modified `ExportHandler.cs`, `SettingsPage.cs`, `CompressedMeshExtensions.cs`, `MeshExtensions.cs`, `CompressedMeshTests.cs` |
| Premium installation | The Premium reference build, not touched (newest file 2026-07-24) |

## Build, tests, publish

| Step | Command | Result |
|---|---|---|
| Clean build | `dotnet build AssetRipper.slnx --no-incremental` (.NET SDK 10.0.401, installed separately) | **Succeeded**, 0 errors, 2 warnings (both upstream `#warning TODO` directives: `AnimatorControllerProcessor.cs(127)`, `SpriteMetaDataExtensions.cs(133)`), 28 s |
| Full test suite | `dotnet test AssetRipper.slnx --no-build` | **607 passed, 0 failed** (AssetRipper.Tests 248, IO.Files 145, Numerics 70, Assets 57, SerializationLogic 54, Yaml 14, AssemblyDumper 10, GUI.Web 9) |
| Publish | `dotnet publish -c Release -r win-x64` in `Source\AssetRipper.GUI.Free` (PowerShell, VS Installer on PATH) | **Succeeded**; `Source\0Bins\AssetRipper.GUI.Free\Release\win-x64\publish\AssetRipper.GUI.Free.exe`, 130,656,256 bytes, unchanged since the previous publish |

Logs: `baseline_build.txt`, `baseline_test.txt`, `baseline_publish.txt` in the validation logs.

## Script Content Levels as shipped (summary; see `Level3_CurrentArchitecture.md`)

- `ScriptContentLevel` has Level0–Level3 (`Level4` is commented out). Default: Level2.
- **Level 3 in this open-source build is functionally identical to Level 2.** `IL2CppManager` only swaps in `RecoveryProcessingLayers` / `RecoveryOutputFormat` for Level 3, and nothing in the open-source code sets those static properties (the closed Premium build does). The settings page shows "not available in the free edition" as the Level 3 description.

## Test environment

| Item | Value |
|---|---|
| Unity editors | 2021.3.45f2, 2021.3.58f1, 2022.3.62f3, 6000.2.6f2 (installed through Unity Hub); 6000.0.79f1, 6000.3.1f1, 6000.5.1f1, 6000.6.0f1 (installed in a separate editors folder) |
| IL2CPP targets | No editor has the Windows IL2CPP player module. All have Android with IL2CPP, NDK, SDK and OpenJDK, so controlled IL2CPP builds are Android arm64 APKs. Windows builds use Mono. |
| Package caches reused | UPM global cache (`%LOCALAPPDATA%\Unity\cache\packages`, TMP 1.4.1/3.0.6–3.0.9, Cinemachine 2.6–2.10, Input System 1.4–1.14, Timeline 1.2–1.8, Post Processing 3.1–3.5, Newtonsoft 3.0–3.2); the local Gradle cache |
| Test data location | A dedicated test data folder outside the repository (projects, builds, exports, Unity import copies, logs) |

## Observations recorded before changes

- TMP MonoScript GUIDs are identical in `com.unity.textmeshpro@3.0.6` and in Unity 6's `com.unity.ugui@2.0.0` (e.g. `TextMeshProUGUI.cs.meta` = `f4688fdb7df04437aeb418b961361dc5`); in Unity 6 `com.unity.textmeshpro` is a 5.0.0 "shim" package that only depends on `com.unity.ugui` 2.0.0.
- Package script GUIDs can be read authoritatively from local package folders: MonoScript identity = assembly (nearest `.asmdef`) + namespace + file name, GUID from the `.cs.meta`, fileID 11500000.
