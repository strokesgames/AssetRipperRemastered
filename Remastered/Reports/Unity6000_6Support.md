# Unity 6000.6 Games

Unity 6000.6 changed how a few kinds of assets are stored. AssetRipper 2.1.0 knows the new fields, but some of the code that uses these assets still looked for the old ones, which are read as empty or 0 there. This report says what changed, what this fork does about it, and how it was checked. Everything here also applies to 6000.7 and Unity 7, except where it says otherwise.

## What was available to test with

- One real 6000.6.0f1 player: Android, Vulkan and OpenGL ES 3, 94 shaders and 12 compute shaders. It has no sprite atlas.
- A Unity 7000.0.0a23 editor. The type tree it stores for sprite atlases has the same 210 fields in the same order as the one of 6000.6, so it stands in for 6000.6 there. Its shaders are a little different, see below.
- A test project with four atlases, 17 sprites, four shaders and two compute shaders, built with 7000.0.0a23 and with 6000.5.3f1, the last version with the old formats.

No 6000.6 editor was available, so no exported project was opened in 6000.6 itself.

## Sprite atlases

Until 6000.5 an atlas lists its packed sprites, and a build contains every one of them. Since 6000.6 the list is gone. Each entry of the atlas has a copy of the sprite's data instead (name, rectangle, border, pivot, mesh, bones, physics shape), and a build only contains the sprites that something besides the atlas refers to. The others are created by the player when a script asks the atlas for them.

`PackedSpriteProcessor` runs before the sprites are processed:

- A sprite of the build is matched with its entry by the key it always had. A sprite without an atlas, which is what a build stores when the atlas comes later, for example from an asset bundle, gets the atlas that has its key. The original atlas is preferred to a scaled variant.
- An entry without a sprite gets a new one, made from the copy. Unity does not store its extrude value there, so it gets the default of 1.
- The sprites become the packables of the exported atlas.

Atlases of earlier versions are not touched.

Before, the sprites that only their atlas used were missing from the export, the exported atlases were empty, and with the sprite export modes Native and Texture2D the atlas texture had no sprites in its import settings.

### Checked

- The exports of the 7000.0.0a23 and the 6000.5.3f1 build have the same 18 sprite assets (17 and the splash screen logo). They are equal except for GUIDs and, for the two small atlases, the order in which Unity had packed the sprites. Two of the sprites are only stored in their atlas.
- The export of the 7000.0.0a23 build was imported into Unity 7000.0.0a23. The pictures of the test sprites change their color with the position, so every point of a sprite shows which pixel it came from. For all 17 sprites the size is exact and the color is off by 0.037 at most, about one pixel. That includes a sprite that was packed rotated by 180 degrees, tight meshes, and an atlas variant at half size whose original is not in the build.
- The asset bundle of the 6000.5.3f1 project has the variant and its original, and its two sprites only know the variant. With the sprite export mode Native, both textures have both sprites now. Their rectangles and pivots are the ones Unity reports, in the size of each texture. This was not imported into Unity.

### Import settings of atlas textures

Three mistakes in the modes Native and Texture2D were there in every Unity version with atlases and are fixed too:

- The empty margin of a sprite was subtracted twice, so the sprite showed a part of the texture next to it.
- The sprites of a scaled atlas variant were outside of their texture.
- Until 6000.5 an atlas and its variant list the same sprites. When a build had both, every one of these sprites was put into two textures, which stopped the whole export. `SharedSpriteProcessor` gives the other atlas a copy of the sprite now, as `PackedSpriteProcessor` does for 6000.6. This happens only in these two modes. In the default mode a sprite is one asset, as before, and the textures of both atlases are imported as sprite textures.

A fourth one was there in all modes: until 6000.5 a sprite without an atlas that an atlas lists had a size of 0 and a pivot that is not a number. It gets the atlas that lists it now, the original before a variant and then the first one in the files of the game.

Sprites in several atlases are normal, so they are not on the list of what was left out or changed. An atlas for which one of these steps fails is on it, and the other atlases still get their sprites.

One limit stays: a texture has one number of pixels per unit in its import settings, so sprites with different numbers in one atlas change their size. The default mode does not have these problems, because every sprite is an asset of its own.

Since 6000.6 the import settings also have `spriteGeometrySubdivision`, which is written as -1 now, like Unity does.

## Shader decompiler (beta)

### Compiled programs

The parameter lists that belong to the compiled programs have a new format, and the version number in front of every program changed from 202012090 to 202605290. The decompiler checks that number, so it rejected every shader of a 6000.6 game and exported dummy shaders.

`ShaderBindingParameterReader` reads the new format:

- a group for the parameters outside any constant buffer and one per constant buffer, each with a list of vectors, one of matrices and one of structs
- textures with their samplers, unordered access views, constant buffer bindings, buffers and inline samplers, one list each
- registers as bindings of two numbers: encoded data, which is 0 in 6000.6.0f1, and a slot, which is the number earlier versions stored

Unity 7000.0.0a23 writes the version number 202609280 and changes the format again: specialization constants come first instead of the parameters outside any constant buffer, a binding has a third number, and on Vulkan the descriptor set moved from the slot into the encoded data. This is read too. A program with specialization constants is reported as failed, because the values they stand for would be lost. No examined shader has any.

Other version numbers, which the alphas of 6000.6 and 6000.7 may have, are still rejected with a message.

### Shared parameters

Parameters that all variants of a program share are stored with the shader asset. Their registers moved from plain numbers into the same bindings in 6000.6, and in 6000.7 for compute shaders. They were read as 0, so textures, buffers and samplers would have been mixed up. `SerializedBindings` is the only place that reads them now.

### Unity 7 shader assets

Shaders and compute shaders of Unity 7 players could not be read at all. Against the newest known layout (6000.7) there are five differences, listed in `Unity7Layout`. The data is copied into the known layout without the new fields. An asset only counts as read when the copy uses it to the last byte.

### Checked

- Every entry in the shader blobs of the 6000.6.0f1 player is read to its last byte by exactly one of the two readers: 14,879 parameter lists and 37,362 programs. For two 7000.0.0a23 players it is 1,562 and 2,655. None of the 6000.6 lists has unordered access views, so their place was only checked with Unity 7.
- The 6000.6.0f1 player for Vulkan, with up to four variants per pass: 86 of 94 shaders are decompiled, before it was none. All 552 variants compile again with Microsoft's compiler. Seven of the other shaders have no Vulkan programs, and one uses a geometry program, which is not decompiled for Vulkan in any version.
- Its 12 compute shaders that have compiled kernels: all 49 kernels compile again.
- The test shaders for Direct3D 11, Vulkan and OpenGL: the text from the 7000.0.0a23 build is the same as from the 6000.5.3f1 build. The only differences are on Direct3D 11, where Unity 7 stores the names of the views that a pixel shader writes to and more of one shader's programs.
- The test compute shaders and five of the seven compute shaders in the default resources are the same as from 6000.5.3f1. Unity changed the source of the other two.

## Components in Unity 7

This is not in 6000.6 or 6000.7. Unity 7 added fields in the middle of some components. Read with the newest known layout, everything after such a field is a few bytes off. That went unnoticed when the last fields of the component were 0, because zeros at the end count as padding: the sorting layer and order of a renderer were wrong, and a sprite renderer lost its sprite and got another color. Otherwise the component could not be read at all, for example the joints and the particle system renderer of the test scenes. `Unity7Layout` leaves the added fields out, the same way as for shaders:

| Component | Added in Unity 7 |
|---|---|
| Every kind of renderer (13 checked) | `m_GlobalIlluminationMeshLod` before the sorting layer |
| Panel renderer | The same, and four fields at the end |
| Hinge, fixed, spring, character and configurable joint | `m_AutoConfigureConnectedOrientation` and `m_ConnectedOrientation` after the connected anchor |
| Reflection probe | `m_ExposureValue` before the blend distance |
| Video player | `m_TonemapMode` before the playback speed |

To find them, a scene with one of every engine component and a set of 27 assets was built into asset bundles with 7000.0.0a23, which store their type trees. Of 133 classes, 107 have the same fields as in 6000.7.0a4. Besides the components above and the shaders, these still differ and are not handled:

- Tilemap: the tiles are stored in chunks. A tilemap without tiles is read.
- AvatarMask and GraphicsStateCollection: new data at the end.
- AnimationClip: most of it is a binary block of unknown format.

### Checked

- The scene with every component was exported and compared with the scene file Unity wrote. 244 of its 247 kinds of components are there, with 7,317 equal values. The 53 different ones are values that a build does not contain, such as `m_StitchLightmapSeams`, or the same bytes written in another way. The other three are the occlusion settings and the list of root objects, which are not exported, and the flare layer, which has another class name in the export.
- All 25 renderers of the test project with the atlases have the same sprite, color, size, sorting and other checked values as in the original scene. Before, all 14 sprite renderers that were compared had lost their sprite.

## Assemblies that the editor provides

The table of assemblies that come with the editor ends with a beta of Unity 6000.2 (6000.2.0b6). Later versions have more engine modules. In 6000.3 there are eight, such as `UnityEngine.HierarchyModule` and `UnityEngine.VectorGraphicsModule`. Since 6000.5 the engine also needs `Unity.Scripting`, `System.Reflection.Metadata`, `System.Collections.Immutable` and `System.Runtime.CompilerServices.Unsafe`, and the editor gives scripts further libraries such as `System.Text.Json` (its folder `BCLExtensions`, which 6000.3 does not have). They were exported as scripts or plugins.

For every version after the table, `EditorProvidedAssemblies` asks the player instead of using names. Every player has a file `ScriptingAssemblies.json` with the engine assemblies and those that came from the project, whatever their name is:

- an assembly listed as a part of the engine is not exported
- an assembly listed as a part of the project is exported, even if it is called `System.Text.Json`
- an assembly that is named like the class library and not in the list came with the editor

Without the file, everything that the engine modules refer to, directly or through other assemblies, counts as provided. In the 6000.5.3f1 test player that finds exactly the four assemblies above.

The default export of the 6000.3.1f1 test player has 9 plugins less than before: the eight engine modules, and `System.Runtime.CompilerServices.Unsafe`, which the player does not have at all. AssetRipper makes that one itself for the decompiler. It only points to a class that scripts cannot use in 6000.3: compiled with the references of 6000.3.30f1, a script with `Unsafe.As` gets the same error with and without this plugin. It also made package restoration add `com.unity.collections` to the manifest, a package that the original project does not have. That is gone too.

Versions up to 6000.2.0b6 only use the table, as before. That includes patches of 6000.0 and 6000.1 that came out after it was made, and they can have modules it does not know: a 6000.0.79f1 game still exports `UnityEngine.IdentifiersModule`, `UnityEngine.InsightsModule` and `UnityEngine.UnityConsentModule`.

## Everything else that changed in 6000.6

From the type trees of 6000.5.11f1 and 6000.6.0f1:

| Class | Change | Effect here |
|---|---|---|
| Mesh | `m_MeshUsageFlags` is gone, two flags for baked collision meshes are new | None: the old field is only written, and only where it exists |
| BuildSettings | `enableDynamicBatching` is gone | Not used |
| LightmapSettings, LightingDataAsset | `m_CAHMap` in the Enlighten data | Copied with the rest |
| BuildReport, ContentSummary, GraphicsStateCollection, RayTracingShader, VisualEffectAsset, CachedSpriteAtlasRuntimeData | Fields added or removed | Not read field by field |
| LightingSettings | Eight fields for the choice of lights while baking, only in the editor | Written with the values Unity gives new lighting settings. Before, they were 0, which asks for 0 light candidates and a light grid of 0 cells |
| GraphicsSettings, EditorSettings, VFXManager | Fields that only the editor uses | Written with 0 or empty, as in a new Unity 7 project |
| UnityConnectSettings, Font | Texts that only the editor uses | Written empty |

The values for LightingSettings are from 7000.0.0a23. It was not possible to check that 6000.6 has the same ones.

## Tests

- `AssetRipper.Export.Tests/Textures/PackedSpriteTests` and `SharedSpriteTests`
- `AssetRipper.Export.Tests/ShaderDecompiler/SerializedBindingsTests` and `ShaderBindingParameterTests`
- `AssetRipper.Export.Tests/Scripts/EditorProvidedAssembliesTests`
- `AssetRipper.SourceGenerated.Extensions.Tests/LightingSettingsTests`
- `AssetRipper.Import.Tests/AssetCreation/Unity7RendererLayoutTests` and `Unity7ComponentLayoutTests`, with eleven components from Unity 7 builds
- `AssetRipper.Import.Tests/AssetCreation/Unity7ShaderLayoutTests`, with a shader and a compute shader from a Unity 7 player
