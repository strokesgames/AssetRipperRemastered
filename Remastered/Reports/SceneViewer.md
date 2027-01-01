# Scene Viewer

The scene viewer shows the scenes and prefabs of a loaded game in the browser. You can fly through a scene, click on an object to see its place in the hierarchy, its components, the values in its scripts, its mesh and its materials, read the C# of a script, and save a single object as a GLB file. It needs no Unity, no export and no internet connection.

There is no setting for it. It changes no export and does nothing until its page is opened.

## Opening it

- **View > Scene viewer** lists all scenes with their number of objects, and below them the 1,000 largest prefabs. A box filters both lists.
- The page of a scene has **Open in the scene viewer**.
- The page of a GameObject, or of one of its components, has **Show in the scene viewer**. The viewer then opens with that object selected and flies to it. This also works for prefabs that are not in the list.

## Using it

| | |
|---|---|
| Look around | Drag with the left or right mouse button, or the arrow keys |
| Fly | W A S D, Q and E for down and up, Shift to go faster |
| Speed | Mouse wheel |
| Move sideways | Drag with the middle mouse button |
| Select | Click. Click again at the same place for what is behind it. Esc selects nothing |
| Fly to an object | Double click, F, or **Fly to** |
| Hide an object | H. Shift+H shows everything again |

**2D** looks at the scene from the front without perspective, which is how 2D games are meant to be seen. Dragging moves the picture and the wheel zooms. A scene made of sprites starts in this view.

**The tree** on the left has all objects of the scene. Grey ones are off in the game. The search box looks for names. `t:Light` finds the objects that have a component with "light" in its class name, scripts included, `t:Door lamp` finds those of them that have "lamp" in their name, and `t:TextMeshPro` finds the texts.

**The selected object** has an orange line around it, also where it is behind something, and thin lines along its edges. Its own colors only get a very light touch of orange. When you stand inside of the selected object, for example in a room that is one mesh, the lines along the edges show it.

**The panel** on the right has the details of the selected object. A field that points to another object of the scene selects that object, other assets open on their own page. If the picture does not show an object, the panel says why, for example because it or one of its parents is off, because the game only shows its shadow, or because the game shows a more detailed version. Such an object is drawn while it is selected. When it is off and has several levels of detail, only the best one is drawn.

**C#** shows the code of a script. The first script of an assembly takes a while, because the whole assembly is prepared. What the code contains depends on the Script Content Level, as in an export. When the methods are empty, as in most IL2CPP games, the first line says so. Methods that Script Content Level 3 recovered look the same as in an export.

**Light** has three choices:

| | |
|---|---|
| Bright | The same soft light everywhere |
| Light of the game | The ambient light, directional, point and spot lights and lightmaps of the scene |
| Colors only | Pictures and colors without any light |

A scene starts with the light of the game when it has lightmaps or lights. When it has none, or when more than 70 % of what there is to see is nearly black with them, it starts with Bright. What you choose yourself stays for the other scenes until you close the tab.

Fog and vertex colors can be switched on separately. Light of the game is not offered for games that use HDRP, because the units of their lights are not supported yet.

## What is drawn

- Meshes with all their materials, also meshes that Unity merged into a combined mesh, with the right part for each object.
- Characters in the pose that the scene or prefab has.
- Sprites, including sliced, tiled and adaptive ones, those that an atlas turned around and those of a scaled atlas variant, in the order of their sorting layers.
- The most detailed version of an object with several levels of detail.
- Texts that stand in the world or on a canvas in the world, see [Texts](#texts).
- Pictures with tiling and offset, transparent and cutout materials, materials that show both sides, and mirrored objects. Transparent things of a linear game are mixed as light, like in the game.

The status line counts what the game shows and the viewer does not: terrain, tilemaps, user interfaces, texts that would be wrong or cannot be read, particles, lines and trails, sprite masks, billboards, meshes made of lines or points, and meshes or textures that could not be read, with the reason. Each entry leads to its object.

### Materials

A game has its own shaders, and the viewer does not run them. It reads from the shader which property is the main picture and which is the main color, how the material blends, and which sides it shows. When a shader has several passes, the first one that does not hide the front counts, so an outline does not turn an object inside out. Without such a mark it looks for the names that Unity's own shaders and common ones use, such as `_BaseMap`, `_MainTex` and `_Color`.

Some games merge many meshes and put their pictures into the layers of one texture array. A shader can say that the number of the layer comes from the mesh, with a property that has the name of the picture and `SliceSource` behind it, for example `_PicturesSliceSource` for `_Pictures`. Then every triangle has the picture of its own layer, in the viewer and in a saved file, and the panel lists the layers. The number is the third part of the first texture coordinate. When the mesh has no whole numbers there, the layer of the material counts. This is also what the rest of a scene gets when it has more than 65,536 parts with a layer of their own, because a damaged file could ask for any number of them.

If the picture is not clear, the object has only its color. Many shaders mix masks, noise and detail textures, and showing one of those as the picture would be wrong in a way that is hard to notice. In the surface scene of Content Warning, 12 of 178 materials have a picture, and all others are drawn in their color. The panel always lists all textures of a material and says which property the color came from.

### Texts

Boards, signs and screens have their texts, in Mono and in IL2CPP games alike. TextMesh Pro (`TextMeshPro` and `TextMeshProUGUI`), `UI.Text` and `TextMesh` are read. The letters come from the font of the game, so they have the right shape, and the viewer puts them where Unity puts them: size, alignment, margins, line breaks, spacing, kerning, colors, upper case, bold and italic, and the tags of rich text. From the material come the color of the face, its thickness, the line around the letters and the shadow. Letters stay sharp from close up.

A click on a text selects it. The panel then has the whole string, the font and the size.

**The viewer shows what is saved in the file.** Many games write their texts while they run, for example names, scores and news. The file then has an example, `-LOADING-` or nothing.

**A text is right or it is missing.** When the font, a letter, a tag or a field cannot be read, the whole text counts in the status line as not drawn, and its reason is beside it:

| Reason | When |
|---|---|
| Font | The font is not in the loaded files |
| Letters | No font that the game would ask has one of the letters |
| Picture | The font has no letters in the file, and they cannot be made from its font file |
| Rectangle | A layout group or a content size fitter calculates the place or the size while the game runs, and the file has 0 for it |
| Script | The fields cannot be read. With Script Content Level 0 this is so for all texts except `TextMesh` |
| Not supported | It uses something from the list below |
| Limit | It has more than 20,000 letters, or the scene more than a million. The copies for shadows and outlines count |

Many fonts are dynamic: the file only has a TrueType font, and the game makes the pictures of the letters while it runs. The viewer makes them from the same font file with a small reader of its own. It does not read fonts with PostScript outlines (CFF) and collections of fonts.

`UI.Text` is drawn with as many pixels as its canvas asks for (Dynamic Pixels Per Unit of the Canvas Scaler), so a sign has the size that it has in the game. Its `Shadow` and `Outline` components are copies of the letters behind them. A `UI.Text` without a font shows nothing in the game, so it does not count as missing. A TextMesh Pro text with a named style (Text Style) gets the tags of that style, from its own style sheet first and then from the one of the settings. When the size of a text with automatic size does not fit into its rectangle, the viewer looks for the size again like the game does when the text appears.

Not supported, so these texts are missing: pictures in a text (`<sprite>`), the tags for another font, a gradient or a rotation, texts from right to left, texts that go on in another one, automatic sizes that make the letters narrower, letters with a horizontal scale, a slant with an angle of its own (`<i angle>`), `duospace`, a named style whose style sheet is not in the loaded files, a page other than the first one and the tag `<page>`, and masks and scroll areas when they cut something off.

Not quite like in the game:

- A mask of a canvas does not cut a text off, and the backgrounds and pictures of a canvas are not drawn. The canvas still counts as a user interface that is missing.
- Glow, bevel, pictures on the letters and light on them are left out.
- A text that the game shows through walls is hidden behind them.
- A font weight other than bold is drawn like the ordinary one, and an own italic font in Unity 6 is up to 2.6 % of the size off.
- `UI.Text` that is aligned by the shapes of its letters (Align By Geometry) is aligned by their widths, which is about a pixel off.
- The bar of the style Highlight covers its letters more than in Unity 6.
- Lines in Chinese and Japanese can also break before a full stop or a closing bracket.

Texts on a canvas that covers the screen are not drawn, like the rest of such a canvas. A saved GLB has no texts, and the panel says so.

### Damaged games

A game with damaged files is loaded without its broken parts, see [What is left out](ExportControls.md#what-is-left-out), and the viewer shows the rest:

- An object whose mesh is damaged is in the tree, and the status line has the mesh with the reason. A component that could not be read is in the panel without its fields.
- A damaged library only costs the code of its own classes. Scripts that use it are shown without it, so their code can be incomplete.
- A damaged mesh or texture is not in a saved file, and the panel says so.

The list of what an export left out is not changed by the viewer.

### Lightmaps

Some games have a lightmap for each time of the day in their resources, and a script loads them. The scene then only has an old one that no player sees. The viewer looks for the one of the day. The scripts of the scene have to name exactly one folder of the resources with lightmaps, one of these has to be called `noon`, `midday`, `day`, `daytime` or `daylight`, and at least 90 % of the objects with a lightmap have to use the same one, because that is the one that is replaced. The log says so. In all other cases, for example when a scene shares its objects between several lightmaps, it keeps its own. It also does when the script has a reference to a lightmap beside the name of the folder: such a scene looks the same at all times.

A shader of a game that knows lightmaps, but none of the keywords that Unity has for the sun, lamps, shadows and light probes, only gets light from a lightmap. Without a lightmap it shows its picture as it is, like in the game. This is known for games since Unity 2021.2, and it is not assumed for shaders made with Shader Graph: 23 of 39 such shaders in Among Us 3D calculate with the sun themselves, without any keyword that says so.

## Saving an object

**Save as GLB** has up to two choices:

- **This object with everything below it** is the object as the viewer shows it: in its size and rotation in the scene, with characters in their pose and without a skeleton. Objects that are off are in the file. Lower levels of detail and renderers that only cast a shadow are not.
- **All of ..., with skeletons and animations** is the whole object at the top. It is the same file that Export Primary Content writes with [Characters and Animations in GLB Models](CharactersInGlbModels.md) on. Such a file has no sprites, so an object that consists of sprites is saved like with the first choice.

If something is not in the file, a sentence in the panel says what. glTF has only one kind of transparency, so materials that add light look like ordinary transparent ones in the file.

## How it works

- The server sends one compact description of the scene (hierarchy, places, materials, lights), then the meshes in pieces, and textures in the size that the screen needs. The largest and nearest things come first.
- Textures are sent in the compressed format of the game when the graphics card can read it (DXT, BC4 to BC7). Others are decoded.
- The page draws with WebGL 2 and a renderer of its own, in Unity's coordinates. It draws only when something changed.
- Everything is drawn into a separate picture first, which the graphics card treats as colors in a linear game. That way it blends amounts of light and not colors.
- A floor or roof can be reached by dozens of lights. Each object gets its eight strongest lights once, and large objects get them for each part of their surface, so no light appears or vanishes while flying.
- The viewer only reads the loaded game. Script fields are read into copies, so the game's own data stays as it was. While an export runs, the viewer answers one request at a time, and the C# of an assembly that was not opened before has to wait until the export is finished.
- As everywhere in the program, other websites cannot use these addresses. Names from a game are only ever shown as text, and the page allows no scripts except its own.

The addresses below `/SceneViewer` are listed in the API documentation of the program (the Swagger page in the Development menu). The binary answers have a version number and can change between releases.

### Fixes that came with it

Using a loaded game from several requests at once was not safe before. These changes also help the existing pages:

- Two requests that read from the same resource file could get the bytes of another asset, without an error. On Content Warning, with 16 requests at a time, 71 of 30,000 answers were wrong before and none after.
- Two requests could load the fields of the same script, and one of them failed.
- A mesh or texture could be read while an export was changing it for a moment. The page of a texture, sprite or mesh now waits for that moment, too. In a stress test without the lock, about 11,600 of 3 million answers were empty or from another place of the file.

Two errors in reading scripts were found with the viewer and are fixed for exports as well:

- A field of the type `char` kept only its lower byte, so any character above 255 became another one.
- Unity does not save fields whose enum is based on `long` or `ulong`, but they were expected. A script with such a field could not be read at all.

## How it was tested

### The test project

The test project was opened as 16 builds: Unity 2021.3, 2022.3, 6000.0 and 6000.3 as Windows Mono, Android ARM64 and Android x86-64 builds, 2022.3 also as a Windows IL2CPP build, 6000.5, the Unity 7 alpha with CoreCLR, and a project with characters. Every scene, prefab, mesh, texture, a sample of the scripts and saved objects were requested over HTTP and read by an independent reader that checks every size and number. There was no error.

### Compared with Unity

A second project was written only for this comparison: seven scenes and a prefab, made with Unity 2022.3. Five of the scenes and the prefab were built as a linear and as a Gamma game, one scene as a game of its own, and one as a bundle for Android with ETC and ASTC textures. Unity wrote the place of every object, all triangles, and its own pictures of the scenes.

- **Places.** All 480 objects are where Unity has them. The largest difference is 0.000008 units.
- **Triangles.** The meshes that can be compared have the same corners, front sides, texture coordinates and materials, also mirrored, combined and compressed ones. Characters follow the same rule as Unity for the side that is in front, which was measured with 26 combinations of mirrored bones, root bones and objects.
- **Textures.** 42 of 50 pictures look the same in both games, and 17 of 18 on the phone formats. The other ones have only one channel and are drawn white, because they are masks in most games, use a wrap mode that mirrors once, or have the format RGB48, which Unity itself drew wrong.
- **Sprites.** All 42 look the same: simple, flipped, sliced, tiled, adaptive, with a cut margin, with a negative size, and turned around by their atlas.
- **Saved objects.** 149 renderers were saved and compared with the picture triangle by triangle. All triangles are there with the same front, and the largest difference is 0.000008 units. The one exception is a mesh made of squares: the library that writes the file cuts some of them along the other diagonal. This is the same in Export Primary Content, and it makes no difference as long as the four corners are in one plane.

The pictures still differ where the [limitations](#limitations) say so: blend shapes, sprite masks, outlines, and shaders that calculate light when the viewer shows only colors.

The project with characters also has numbers written by Unity itself. 37,895 places of objects differ from Unity's by at most 0.000008 units. 15 of its 16 characters have the same pose within 0.00002 units. The other one has no bones in the build, see [Limitations](#limitations).

### Texts compared with Unity

A third project was written only for texts: 347 of them in all kinds of sizes, alignments, line breaks, styles, tags, materials and fonts, with `TextMeshPro`, `TextMeshProUGUI`, `UI.Text` and `TextMesh`. It was made with Unity 2022.3 (TextMesh Pro 3.0) and 6000.0 (the one in Unity's user interface package), and built as Windows Mono, Windows IL2CPP and Android ARM64 IL2CPP. Unity wrote the four corners, the place in the picture and the colors of every letter, and its own pictures.

- **TextMesh Pro, 310 texts that the game shows.** With Unity 2022.3, 284 have every letter at the same place, with the same color and picture (the largest shift is 0.0003 of the size of the text), one is 1.1 % of the size off, and 25 are missing with their reason. With 6000.0 it is 283, two and 25. The other one there has its own italic font and is 2.6 % off.
- **`UI.Text`, 15 texts.** 14 have every letter within one pixel of the text. The other one is aligned by the shapes of its letters, which the viewer does not do, and is 1.3 pixels off.
- **`TextMesh`, 15 texts.** Unity does not give their letters away, so only the pictures were compared, and they look the same.
- **Mono and IL2CPP.** The letters of the IL2CPP builds are the same numbers as in the Mono build. The only exception are 2 of 346 texts between Windows and Android with 6000.0: their letters are in the picture of the font in one build, and come from the font file in the other. The test project has 4 texts, and they are the same in its Mono, Windows IL2CPP, ARM64 and x86-64 builds.
- **Fonts without letters in the file.** The letters that the viewer makes from a font file stand where Unity puts its own, within 0.0005 of the size.
- **A second project with 204 texts** has what the first one does not: named styles, 56 tags, fonts and letters with a scale, fallback fonts with several pictures, 24 materials, pages, shadows and outlines of `UI.Text`, canvases with other numbers of pixels, and `TextMesh`. With Unity 2022.3, 160 are the same, 15 are missing with their reason and 5 are different. With 6000.0 it is 156, 17 and 7. The different ones: bold letters from a fallback font and spaces in a justified line (both below 0.03 of the size), a font with a scale and a baseline of its own in Unity 6 (0.054), a long word in Unity 6 (0.027), a bold italic `UI.Text` (1.3 pixels), and the copies for a shadow and an outline. These have the color of Unity and, in 6 of 7 texts, the same number, but their places were not compared one by one. Of 15 `TextMesh`, 14 have the box that Unity gives, and the one with a font made by hand is 0.2 of 1.7 units off.

### Real games

| Game | Unity, pipeline | Scenes | Largest scene | Requests |
|---|---|---|---|---|
| Content Warning | 6000.0, URP | 6 | 7,784 objects | 4,886 |
| Among Us 3D | 2022.3, URP, IL2CPP | 8 | 73,610 objects | 3,982 |
| Lethal Company | 2022.3, HDRP | 19 | 2,861 objects | 7,752 |
| Scam With Your Friends | 6000.3, URP | 6 | 24,923 objects | 5,400 |
| Among Us | 2022.3, built-in, IL2CPP, 2D | 10 | 2,793 objects | 5,853 |
| Gorilla Tag | 6000.2, URP | 25 | 47,866 objects | 6,759 |

These requests asked for all meshes and textures of all scenes and of the largest prefabs, for the details of up to 200 objects in each, and for some scripts and saved files. All of them were answered, no answer was damaged, and the log of the program had no error. One answer was the sentence that a script is not in the assembly that the game names, which is true. A scene of each game was also opened in a browser the way a person does it: from the menu to the list, into the scene, flying, clicking and searching. Reading code, saving, and the way from an asset page into the viewer were tried in some of them.

- **Texts.** The largest scene of Gorilla Tag shows 1,052 texts. 1,042 are drawn, and the other 10 have no font, so the game shows nothing for them either. The scenes Skeld and Title of Among Us 3D have all of their 529 and 127. Two scenes of Content Warning have 124, and 4 are missing: two fonts cannot be made from their font file, and two texts are placed by a layout group. The bowling alley of Rec Room (IL2CPP) has 25, and 15 are missing because a layout group places them. Its sign with 2,800 pixels for each unit is 0.62 wide, like in Unity. For 15 texts of Gorilla Tag and 15 of Among Us 3D, an independent reader confirmed the string, the font, the size and the place. An earlier state was also opened on 12 scenes and prefabs each of Among Us and Scam With Your Friends and on 2 scenes of Lethal Company, and drew their texts.
- **Speed.** Measured in Chrome at 1600 x 900 on a laptop with integrated Intel graphics, with the native program that a release has. Among Us 3D's scene with 73,610 objects had its first picture after 0.7 seconds and was complete after 1.1. With the processor fully busy with other work, this took 4.7 and about 13 seconds, and the surface scene of Content Warning, with 3,911 objects, took 1.2 and 1.5. While flying, Content Warning and Among Us 3D reached the 144 pictures per second of the screen, also with the light of the game in Content Warning. Gorilla Tag reached 60 on a screen with 60, and between 30 and 60 with the light of the game.
- **Speed with texts.** The largest scene of Gorilla Tag was opened five times with and five times without texts, in turns, on a busy PC and in a build that is not optimized. The first picture was there after 3.2 instead of 3.0 seconds (the middle one of the five), and everything except the letters after 8.4 instead of 5.9. The pictures with the letters come last: in three later runs they were there after 10.6 to 15.0 seconds. The status line counts them while they load.
- **Clicks.** At 4,000 points in a large scene of Among Us 3D, two scenes of Content Warning and the menu of Among Us, the object that a click selects was compared with the one in the picture. No click selected a wrong object. 331 points were background, where there is nothing to compare. At 3 points the click found nothing although the picture was not quite the color of the background: these are pixels at the edge of an object, which the object covers by a quarter. Finding an object takes 0.2 to 1.2 ms on average.
- **Lights.** At 4,117 places in two scenes of Content Warning and in the largest one of Gorilla Tag, the lights that the picture uses were compared with all lights that reach the place. None was missing.
- **Texture arrays.** The compiled shader of one combined mesh of Gorilla Tag was read to see where the number of the layer comes from. In the largest scene of the game, the mesh has the layers of 816,672 triangles, and 436,853 of them have another layer than the one that their material names. All of them were compared with the files of the game by an independent reader, and none had a wrong picture.
- **Lightmaps.** The scripts of 11 of the 25 scenes of Gorilla Tag name a folder with lightmaps. The viewer shows the one of noon in 8 of them. Two scenes keep their own because their script refers to it, which is also what the C# of that script does, and one because its objects share two.
- **First light.** 35 scenes of Content Warning, Among Us 3D and Gorilla Tag were opened. The 33 with lights or lightmaps started with the light of the game, and at most 31 % of a picture was nearly black in it. None of them needed the bright light. A dark floor of Scam With Your Friends did, and it became bright by itself.
- **Memory.** Opening all scenes of Content Warning took about 200 MB.
- **Saved objects.** Ten objects of Content Warning with up to 335 renderers, among them a house, a tree, pipes with several levels of detail and two skinned meshes in their pose, four parts of the menu of Among Us, and a floor and a character of Scam With Your Friends were compared with the picture triangle by triangle. All triangles were there, and the largest difference was 0.02 mm (0.1 mm in the menu, which has parts more than 2 km apart).
- **Beside an export.** The native program exported Content Warning while the viewer was used the whole time, 8 requests at once and 1,224 in all: meshes, textures, details and saved objects. No answer differed from the same one without an export. The exported project equals one of the program without the viewer: 11,940 files, none of them different apart from the random GUIDs that every export has.

The unit tests cover the format, the reading of scenes, materials, textures and meshes, the details, the answers of the server, and the scripts of the page. The tests of the scripts run in Node.js 22 or newer and are skipped without it.

Not tested: Firefox, Safari, Linux and macOS with a real graphics card, games for consoles, and light maps with the encodings RGBM and double LDR in Gamma games. A light map in BC6H of a Gamma game has the right shape and is about 20 % brighter than in Unity.

## Limitations

- Terrain, tilemaps, user interfaces, particles, lines and trails, billboards, and meshes made of lines or points are counted but not drawn.
- The shaders of the game do not run, so water, blended ground textures, outlines, glowing surfaces and similar effects are missing, and some materials have only a color.
- Whether a shader takes light from lamps is read from its keywords and not from its program. A hand-written one that knows lightmaps and calculates with the sun without a keyword for it shows its picture as it is.
- A texture that a script sets while the game runs is not known. A sky made this way is white.
- What a shader does with the vertices of a mesh is not done. Parts that the shader hides, moves or colors by itself are all there, in the color of the material. The lobby screen of Among Us 3D has a layer of cracks 12 to 16 mm in front of its texts, which its shader draws in black when the material says so, and the file says so. The viewer draws this layer in the grey of the screen, so it only shows where it covers pieces of the letters behind it.
- No shadows, normal maps, reflections, sky boxes, animations or physics. Blend shapes are not applied.
- Characters whose skeleton was removed by Unity's "Optimize Game Objects" option stand in the pose of their mesh.
- One scene at a time. Games that load several scenes together show them one by one, so a floor or a building can be in another scene.
- What only a second camera sees in the game, such as a map on a screen, is in the picture like everything else.
- Many games build their levels from prefabs while they run. Their scenes are nearly empty, and the prefabs are in the list.
- Sprite masks are counted but do not hide anything, and sorting groups are ignored.
- A light that the game limits to some layers lights everything, unless none of the objects is in these layers.
- Textures with a single channel are drawn white, and the wrap mode that mirrors a texture once is drawn like clamping.
- While the first script of a large assembly is prepared, clicks on objects with scripts can wait for some seconds.
- The browser needs WebGL 2. Without it, the tree and the details still work.
