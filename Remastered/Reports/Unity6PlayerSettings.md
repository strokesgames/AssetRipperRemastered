# PlayerSettings on Unity 6

PlayerSettings (class 129) has no generated class, so AssetRipper reads it with the embedded type trees and exports it as `ProjectSettings/ProjectSettings.asset`. Unity 6 players differ from those trees in two places. This report describes both differences, the evidence for them, how they are handled and how the result was checked.

## The release-only flag `captureStartupLogsBaked`

Every Unity 6 player examined (6000.0.32f1 to 6000.6.0f1, Windows, Android and iOS) stores PlayerSettings four bytes longer than the release type tree. Since 697389b05, AssetRipper reads four extra bytes at the end and discards them, assuming that they come after the last known field. They do not:

- On 6000.3 and later, the last four bytes hold the value of `allowedHttpConnections` (3, Unity's default, in every project examined), and the four bytes that the tree reads as `allowedHttpConnections` are zero. The extra field therefore comes before `allowedHttpConnections`, and discarding the last four bytes exported `allowedHttpConnections: 0`.
- Every field up to `legacyClampBlendShapeWeights` is read at the right offset. In the corpus project, every value through `qualitySettingsNames` matches the project's `ProjectSettings.asset`, and games with a non-empty `projectName` or `organizationId`, or with `legacyClampBlendShapeWeights` set, read those values correctly.
- Unity 2023.2 added the editor-only map `captureStartupLogs` (one flag per platform). 2022.3.62 players have neither the map nor the extra four bytes. The examined players from 6000.0.50f1 to 6000.2.9f1 and the 7000.0.0a23 player contain the field name `captureStartupLogsBaked`, which the type trees lack. In the string tables of the 6000.0.50f1 and 6000.0.58f2 players, the PlayerSettings field names are stored in runs that follow the serialization order, and in the run that holds the last fields, `captureStartupLogsBaked` comes directly after `insecureHttpOption` and before `androidVulkanDenyFilterList`. In the 6000.0.67f1, 6000.0.79f1, 6000.2.6f2, 6000.2.9f1 and 7000.0.0a23 players, whose tables are more reordered, it stays next to one of these two fields. 6000.3 players do not contain the name, nor those of some other release-only fields such as `mobileMTRenderingBaked` and `playerMinOpenGLESVersion`.

AssetRipper inserts `bool captureStartupLogsBaked`, followed by an alignment to four bytes, between `insecureHttpOption` and `androidVulkanDenyFilterList` in the release tree. The editor stores the map instead, so the flag is not exported.

## The iOS thermal state settings on 6000.3.21 and later

`adjustIOSFPSUsingThermalState`, `thermalStateSeriousIOSFPS` and `thermalStateCriticalIOSFPS` first appear in the 6000.5 type trees, and Unity added them to 6000.3 later. The newest 6000.3 tree is from 6000.3.20f1 and lacks these 12 bytes, so the PlayerSettings of 6000.3.24f1, 6000.3.26f1 and 6000.3.28f1 players was unreadable. The editor of 6000.3.28f1 writes the three settings after `preserveFramebufferAlpha`, as 6000.5 does, and the players store them in the same place, as a padded bool and two integers. 6000.3.18f1 players do not have them. The first release that has them is between 6000.3.21f1 and 6000.3.24f1, so for every 6000.3 release after 6000.3.20f1 the layout with the settings is tried first and the layout without them second.

Other minor versions whose trees lack the settings may have received them in a later release too: the newest 6000.4 tree is from 6000.4.12f1 and has no thermal state settings, and no newer 6000.4 player was available. So the same two layouts are tried for every Unity 6 release that is newer than the newest release of its minor version in the trees (for example 6000.0.81f1, 6000.4.13f1 or 6000.6.0f1). Releases that the trees cover keep their tree, and a tree that already has the settings is not changed.

## How the corrections are applied

`PlayerSettingsLayout` (in `AssetRipper.Import/AssetCreation`) builds the corrected trees for Unity 6000.x players, and `GameAssetFactory` tries them before its default read. A corrected layout is used only when it reads the object to its last byte. Otherwise the default handling applies unchanged, including the four-byte fallback for versions whose trees do not have `androidVulkanDenyFilterList` (6000.0.4 and older). The import log names the correction that was used, for example `PlayerSettings for Unity 6000.3.1f1 was read with the release field captureStartupLogsBaked, which the embedded type trees lack.`

## Differences from upstream

The corrections are not behind a setting, because they fix how the data is read. So for Unity 6 players the exported `ProjectSettings/ProjectSettings.asset` differs from upstream AssetRipper's, and a parity comparison with an upstream build shows these differences even with every added setting off:

- 6000.3 and later: `allowedHttpConnections` has the player's value (3 in every examined project) instead of 0.
- 6000.3.24f1 and later 6000.3 players: PlayerSettings is read, so `ProjectSettings.asset` is exported with the thermal state settings, where upstream logs a read error and exports no `ProjectSettings.asset`.
- 6000.0 to 6000.2: the Vulkan filter lists and the filter list assets after `insecureHttpOption` are read from their real offsets. They were zero in every examined player, so the exports did not change.

## Validation

All 33 Unity 6 players available were read through `GameAssetFactory`:

| Players | Versions | Before | After |
|---|---|---|---|
| Corpus project: Windows Mono, Android IL2CPP for ARM64 and x86-64 | 6000.0.79f1, 6000.3.1f1 | Read, last field shifted on 6000.3 | Read exactly |
| Static batching and shader test projects: Windows, macOS | 6000.0.79f1, 6000.2.6f2 | Read, fields after `insecureHttpOption` shifted (all zero) | Read exactly |
| Hollow Knight: Silksong, Dictators: No Peace, Content Warning, Gorilla Tag | 6000.0.50f1 to 6000.2.9f1 | Read, fields after `insecureHttpOption` shifted (all zero) | Read exactly |
| Animal Company, MR DONALD Demo | 6000.3.12f1, 6000.3.18f1 | Read, last field shifted | Read exactly |
| Scam With Your Friends | 6000.3.26f1 | Unreadable | Read exactly, with the thermal state settings |
| 14 builds of 8 other projects: Windows, Android, iOS | 6000.0.32f1 to 6000.6.0f1 | Read with shifted fields, or unreadable for the four 6000.3.24f1 and 6000.3.28f1 builds | Read exactly |

2021.3, 2022.3 and Unity 7 players are read as before.

For eight of these builds the project's `ProjectSettings.asset` was available and was compared field by field. In the corpus builds, every release field that the editor also stores matches the project's value. Two release fields are written differently: `productGUID` has the same value but is written as four integers instead of Unity's hexadecimal string, as for every GUID in a type tree object, and `qualitySettingsNames` is only filled in builds. The other six builds (6000.3.24f1 to 6000.5.3f1) match too, apart from a few settings that differ between the build and the current project (for example the product name of a rebuilt project) and the preloaded assets, which builds extend. The thermal state settings of the 6000.3.28f1 build match the editor's values.

The corpus build of 6000.3.1f1 for Windows was exported with the Debug build. The export log has no errors, and `ProjectSettings/ProjectSettings.asset` differs from an export without the corrections only in `allowedHttpConnections`, which is now 3 as in the original project instead of 0.

## Tests

`AssetRipper.Import.Tests/AssetCreation/PlayerSettingsLayoutTests` reads the PlayerSettings of the corpus players of 6000.3.1f1 and 6000.0.79f1 (stored in `PlayerSettingsFixtures`, with the company name replaced by a string of the same length) through `GameAssetFactory`:

- 6000.3.1f1: `allowedHttpConnections` is 3 in the release and editor fields, and the product name, screen size, color space, input handler, bundle version and quality level names match the project.
- The same data with `captureStartupLogsBaked` set: the flag is read as true and the Vulkan filter lists stay empty.
- 6000.0.79f1: the flag is read and the fields after it match the project.
- The 6000.3.1f1 data with `metalUseMetalDisplayLink` and the thermal state settings inserted, read as 6000.3.28f1: the thermal state settings are in the editor fields with their values, and the fields after them are correct.
- The same data without the thermal state settings, read as 6000.3.24f1: the layout without them is used.
- The 6000.3.1f1 data rearranged into the 6000.4 layout (without the holographic settings, with `metalUseMetalDisplayLink` and `enableDirectStorage`): read as 6000.4.12f1 with the flag; with the thermal state settings inserted, read as 6000.4.13f1 with them, while 6000.4.12f1, which the trees cover, stays unreadable.
- The 6000.0.79f1 data read as 6000.0.81f1, which is newer than the trees: the layout with the thermal state settings is tried and rejected, and the flag layout is used.
- Data that no layout reads exactly stays unreadable.

## Limitations

- The position of `captureStartupLogsBaked` comes from the order of the field names in the 6000.0 to 6000.2 players. 6000.3 and later players no longer contain the name, so for them the data only shows that four extra bytes lie between `legacyClampBlendShapeWeights` and `allowedHttpConnections`, and they are read at the same place. Every player examined stores the flag as zero, because no examined project captures startup logs.
- Players of 6000.4 releases newer than 6000.4.12f1, the newest 6000.4 tree, were not available. The thermal state settings are tried for them, as described above, but this was only tested with rearranged corpus data. If they changed in other ways, their PlayerSettings stays unreadable.
- Unity 7 PlayerSettings is still unreadable (see [Unity7CoreClrSupport.md](Unity7CoreClrSupport.md)).
- `productGUID` is exported as four integers.
