# HDR Texture Export

Some textures hold values above 1: skies, reflection probes, lightmaps, and textures that store data such as positions. Unity keeps them in HDR formats. By default every texture is saved in the Image Export Format, which is PNG unless you change it, and PNG ends at 1, so the bright parts are cut off.

"Save HDR Textures as EXR" on the Additional Features tab (`ExportHdrTexturesAsExr`, off by default) saves exactly these textures as EXR files. It works for the Unity project export and the primary content export. All other textures are not affected.

## Which textures

Only the format in the game counts:

| Format | EXR channels |
|---|---|
| BC6H | 16-bit |
| ASTC HDR | 16-bit |
| RHalf, RGHalf, RGBAHalf | 16-bit |
| RGB9e5 | 16-bit, which holds each of its values exactly |
| RFloat, RGFloat, RGBAFloat | 32-bit |

- Textures, cubemaps, texture arrays, cubemap arrays and 3D textures are covered.
- RGBM and doubleLDR lightmaps are not HDR textures. They are 8-bit images that a shader unpacks, so they are exported like before.
- If the texture would be an EXR or HDR file anyway, because of the Image Export Format or because the original file was one and "Prefer Original Texture Extension" is on, it stays that. Both hold values above 1.
- Lightmaps that belong to a scene follow the Lightmap Texture Export Format in the Unity project export. Yaml, the default, keeps every value. With Image, HDR lightmaps become EXR files if the setting is on. With Exr, only HDR lightmaps are EXR files. Direction maps, shadow masks and packed lightmaps are 8-bit data and follow the Image Export Format, because an EXR file changed their numbers and lost their alpha.
- The preview in the web interface is still a PNG. Models still contain PNG textures, because glTF only knows PNG and JPEG.

## The files

For a game in the Linear color space, the EXR file has the values from the game, without any conversion. For a game in the Gamma color space, see below. Colors are not multiplied by alpha. The file always has red, green and blue, and it has alpha only if at least one pixel is not opaque. The rows are ZIP compressed. The six faces of a cubemap are below each other, like in the PNG files.

Before this, an EXR file of an HDR texture was wrong: BC6H, ASTC HDR and all texture arrays were cut off at 1 first, then the values were treated as sRGB (0.5 became 0.21, 4.0 became 25.3) and multiplied by alpha. This is fixed with the setting off as well.

### Games in the Gamma color space

The colors in EXR and Radiance HDR files are linear. When Unity imports one into a Gamma project, it changes every color with `Mathf.LinearToGammaSpace`: the sRGB curve below 1, and a power of 1/2.2 above it. It does this whatever the sRGB option and the texture type say, in Unity 2022.3 and 6000.0. The textures in such a game went through that already. So when the PlayerSettings of a game say Gamma, the file gets the opposite conversion, and the import gives the values of the game back.

- These EXR files always have 32-bit channels, because the converted values can be too big for 16 bits.
- Alpha is not converted.
- Without PlayerSettings, for example when only asset bundles are loaded, the color space is unknown, and the values are written like for a Linear game.

## Import settings

An HDR texture that is saved as EXR or HDR gets these import settings:

| Setting | Value | Reason |
|---|---|---|
| sRGB | Off | The values are the ones the game uses. HDR formats have no sRGB variant. |
| Alpha Is Transparency | Off | It would recolor transparent pixels. |
| Format, compressed in the game | Automatic, high quality | This is BC6H on desktop platforms. |
| Format, not compressed in the game | The format from the game | BC6H has no negative numbers and less precision, which breaks textures that store data. |
| Texture Type, HDR lightmaps | Lightmap | Unity then stores the lightmap in the encoding that the project uses. |

## How it was tested

- Unit tests build textures with known values in each format, export them and read the EXR files back. For the Gamma color space, they use values that Unity gave for a file with known colors.
- The two BC6H reflection probes of Content Warning and one reflection probe and two lightmaps of another game were compared with the texture data in the game, decoded by Blender. All five are identical in every pixel. The brightest value is 48.6.
- Unity 2022.3 and 6000.0 imported 11 exported files, and the imported textures were compared with the texture data of the game, both read back from the graphics card: seven generated textures (BC6H, half, float and RGB9e5, as textures, cubemaps and a lightmap) and the three reflection probes and one of the lightmaps above. This was done in a Linear project with files of a Linear game, and in a Gamma project with the same textures exported from a test game set to Gamma. All 44 comparisons passed. The generated textures came back exactly, except that floats differ by up to 0.0001% in the Gamma project. The BC6H textures of the games lose a little because Unity compresses them again: 0.13% on average for the lightmap and less than 0.05% for the probes.
- With the setting off, the two reflection probes of Content Warning are the same PNG files as before. With it on, the only other file that changes is a material that refers to one of them.

## Limitations

- An HDR texture whose decoded pixels take more than 2 GB is not exported, for example a BC6H cubemap with 8192 pixels per side.
- Unity imports cubemaps with 16-bit colors. In a Gamma project, a cubemap can not be brighter than 154.6 after the import, whatever the file has.
- Negative numbers in textures of a Gamma game become 0 when Unity imports the file. Its import never gives a negative number in a Gamma project.
- Unity makes new mipmaps on import. The mipmaps of a reflection probe are blurred for rough surfaces, and an imported cubemap does not get that unless Convolution Type is set to Specular (Glossy Reflection). The export sets it for EXR files of the reflections that were baked for a scene, see [BakedLighting.md](BakedLighting.md). Other cubemaps keep plain mipmaps, because the build does not say how they were made.
