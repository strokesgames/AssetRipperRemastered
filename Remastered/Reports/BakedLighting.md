# Baked Lighting

A scene with baked light keeps it in a file next to the scene, `LightingData.asset`. It says which lightmap belongs to which object, and it has the reflection probes, the light probes and the ambient light of the bake. Builds do not contain this file. They contain its parts, and the Unity project export puts them together again.

## What went wrong with Unity 6

Since Unity 2023.2, the editor has a built-in asset with the name `LightingData` and the same class. Scenes that were never baked point to it. The exporter replaces copies of built-in assets with a reference to the built-in one, and for this class it only compared the name. The generated files have that name too, so every scene of a Unity 6 game got the built-in asset, and no `LightingData.asset` was exported. The lightmaps were in the project, but no object used them.

Now two rules decide whether an asset can be replaced by a built-in one:

- An asset that was generated during the export never is, whatever its name. This also covers the meshes of Static Mesh Separation, which can look like the built-in cube.
- Lighting data is compared by its content. It is only the built-in one if it has no lightmaps, no objects in a lightmap and no light probes, and its only reflection is the default sky of the editor. If the file with the reflection was not loaded, for example because only the bundle of the scene was opened, a scene that has a sky reflection but no light probes object counts as never baked. Every bake makes that object, even without light probes.

So a scene that was never baked still points to the built-in asset, like in the original project.

## What the lighting data contains

| Content | Where it comes from |
|---|---|
| Lightmaps, direction maps, shadow masks | The lightmap settings of the scene |
| Objects and terrains in a lightmap, with index, scale and offset | The renderers and terrains of the scene |
| Lights and what was baked of them | The lights of the scene. Unity leaves out realtime lights. They are listed here, which has no effect. |
| Light probes | The light probes asset of the scene |
| Ambient light | The render settings of the scene |
| Reflection probes | The texture that the build stores in each probe, and the reflection of the sky from the render settings |
| Meshes for realtime global illumination | The additional vertex stream of the renderer, in builds of Unity 2020.1 and newer |
| Enlighten data | An empty asset bundle. Since Unity 2020, it has the form that Unity writes for a scene without realtime global illumination. |

Baked reflection probes were empty in the exported project before, in all Unity versions. In a project, only the lighting data knows the texture of a probe, and it was not written there.

Before, every object in a lightmap also got its own mesh as an additional vertex stream. Unity only does this for realtime global illumination. Builds older than 2020.1 do not say whether there was a stream, so nothing changed for them.

## Hashes

Every `Hash128` in the exported YAML files had the four bytes of each group in the wrong order. This showed up in the hash of a terrain in the lighting data. The bytes are now written in their order, like Unity does it. This changes the hashes in every export, not only in lighting data.

## Lightmap Texture Export Format

Yaml, the default, keeps every value. With Exr, only lightmaps with HDR colors are EXR files. Direction maps, shadow masks and packed lightmaps follow the Image Export Format. They were EXR files too, which changed their numbers and lost their alpha channel, so scenes with directional lightmaps were lit wrong.

With Image, lightmaps end at 1 like every other image, unless Save HDR Textures as EXR is on. The same goes for reflection probes with every setting. See [HdrTextureExport.md](HdrTextureExport.md).

## Reflections on rough surfaces

The smaller mipmaps of a baked reflection are blurred for rough surfaces. An image file only has the biggest one, and Unity makes the others again on import. With Save HDR Textures as EXR on, the exported cubemaps of a bake now have the import settings that Unity uses for its own ones (Convolution Type Specular, Fixup Edge Seams). Unity 6000.0 then made the original mipmaps again: every one of the eight was compared, and the average difference is 0.0003 or less. Without these settings it was up to 0.04, with an average brightness of 0.09.

PNG and other files with 8 bits per channel keep plain mipmaps. Unity makes the blurred ones about 50 % too bright for them, which was further from the original than no blur at all.

## How it was tested

A test project with ten scenes was baked with the CPU lightmapper and built for Windows with Mono in Unity 6000.0.79f1, 6000.3.30f1, 6000.5.3f1 and 2022.3.62f3. The scenes cover directional and shadow mask lightmaps, static batching, prefabs, a terrain, light probes, reflection probes, a bake over two scenes at once, a scene without a sky, and scenes that were never baked. Each build was exported with the default settings and imported into the same Unity version. A script then read every scene in both projects and rendered a picture of it.

| Checked in the three Unity 6 versions | Result |
|---|---|
| Scenes with their own lighting data, and scenes with the built-in one | Like the original, except for one scene that had none at all. It gets an empty one and looks the same. |
| Lightmap index, scale and offset of every object | Equal |
| Pixels of the lightmaps, direction maps and shadow masks | Equal |
| Positions and values of the light probes, ambient light | Equal |
| Baked reflection probes | All there. Pixels above 1 are cut off, because images are PNG files by default. |
| Pictures | On average less than 1 of 255 off in every scene |

Before, 6000.0.79f1 had 74 differences in the same comparison, and eight of the ten pictures were wrong, the worst one by 30 of 255 on average.

The fields of the lighting data were compared too, as the editor writes them. What is left in Unity 6 are realtime lights in the list of lights, the name of the file for a bake over several scenes, and the 14 or 15 unused bytes between the header and the block list of the empty asset bundle, where Unity leaves whatever was in memory.

The empty bundle was wrong before: its header said that the file has a size of 0, without compression, and the block list at its end was missing. The editors accepted it, but now it is byte for byte what Unity 2020.3, 2022.3, 6000.0, 6000.3 and 6000.5 write, except for the unused bytes. The test project was exported and imported again with it in 6000.0, 6000.3, 6000.5 and 2022.3, with the same results as before. In Unity 2021.3 the original has bundle version 8 and the export has version 7, which have the same content. Exports with version 7 (Unity 2020.1 to 2022.1) have not been opened in an editor yet. For versions before 2020 there was no original file to compare with, so their bundle did not change.

With Lightmap Texture Export Format set to Exr and Save HDR Textures as EXR on (checked in 6000.0.79f1), the reflection probe with pixels up to 21 is right as well, and every picture is less than 0.04 of 255 off on average. Direction maps and shadow masks are then 0.0003 off on average, because Unity compresses the PNG files again.

In Unity 2022.3, the scenes that were baked gave the same results. Compared with the export from before these changes, only the ten `LightingData.asset` files are different: all of them have the corrected empty bundle, and the five with lightmaps also have the meshes, terrain values and reflection probes described above. All other files are the same.

Gorilla Tag (Unity 6000.2) and Content Warning (6000.0) were exported without importing them. All 25 and 6 scenes have lighting data of their own, every lightmap and object it refers to exists, and none of the object numbers are wrong.

## Limitations

- **Realtime global illumination** (Enlighten) does not come back. Its data is in a separate folder of the build. The lightmaps of such a scene work, but the light that bounces in real time is missing until the lighting is generated again. Unity says so when it imports the project: "Lighting data asset 'LightingData' is inconsistent because 14 files out of 14 are missing." The number depends on the scene.
- Generating the lighting again makes other lightmaps than the original ones. Builds do not contain the bake settings that only the editor uses, such as the resolution and the number of samples, so the exported lighting settings have default values for them.
- In Unity 2022.3, a scene that was never baked has no lighting data. Unity calculates its sky light during the build. The export has this light, so the scene looks like it does in the game.
- Adaptive Probe Volumes were not tested.
