# Characters and Animations in GLB Models

Export Primary Content writes every prefab and scene as a GLB file. Those files have no skinned meshes: a character is only a tree of empty objects. With the setting **Characters and Animations in GLB Models**, the files also get skeletons, skins, blend shapes and animations, ready for Blender and other programs that read glTF 2.0.

The setting (`IncludeCharactersInModels`) is on the Additional Features tab and off by default. It does not change Export Unity Project, because Unity projects have all of this anyway. While it is off, the log says once per export how many skinned meshes are left out.

## What is exported

| File | Skeletons and skins | Blend shapes | Animations |
|---|---|---|---|
| Prefab | yes | yes | yes |
| Scene | yes, without the skinned meshes that the game hides at the start | yes | yes |
| Single mesh | no, because a mesh alone does not know the names and parents of its bones | yes | no |

- **Skeleton and skin.** Every object of the hierarchy is a node, and the bones are the same nodes. The rest pose is the pose that the prefab or scene has in the game. The root of a prefab keeps its rotation and scale, only its position is dropped. Some skeletons have one more node above them whose name ends in ` (armature)`, see [In Blender](#in-blender).
- **Hidden meshes.** Prefabs often have dozens of outfits of which the game shows one. They are all in the file, and the names of the hidden ones end in ` (hidden)`, so they can be selected by name and deleted in one step. In a scene they would lie on top of each other, so scene files leave them out.
- **Levels of detail.** Many characters have several versions of their mesh, and the game shows one of them, depending on the distance. Scene files only have the most detailed one. A level without a mesh does not count, for example when a script sets the mesh later or when the level is made of particles. Prefab files have all of them, on top of each other. This is about skinned meshes. Those without a skeleton come with all versions, as with the setting off.
- **Blend shapes** keep their names and the slider positions of the renderer. A shape with several frames becomes one shape key for each frame: `Smile (40)` and `Smile`.
- **Animations.** Every object with an Animator or an Animation component gets its clips: those of its controller with all layers, states and blend trees, those that override controllers put in their place, and legacy clips. Positions, rotations, scales and blend shapes are exported. Root motion moves the object on from where it stands when the Animator has Apply Root Motion on. Loop Pose is applied as Unity does it.
- **Equal meshes are stored once.** With the setting on, objects with the same mesh and materials share it, also objects without a skeleton. Files with many equal objects become smaller than with the setting off, although they hold more.

### Names of animations

An animation is called like its clip. When several objects of the file are animated, the name of the object comes after it: `Walk|Guard`. Names are never longer than 63 bytes, because Blender cuts them there, and equal names get a number: `Walk|Guard (2)`.

### Every clip is complete

glTF and Unity return everything that a clip does not move to its rest pose. Blender leaves it where the clip before it put it. So every clip of an object has a key for each bone and blend shape that any of its other clips moves. Switching from one clip of an object to another never mixes two poses.

A character can have several animated objects, for example one for the body and one for each hand. The game plays their clips at the same time, so they do not reset each other: after a clip of the hand, the hand keeps its last pose while a clip of the body plays.

### Equal objects share their animations

A scene can have hundreds of equal characters with dozens of clips each. The animations are written once, for one of them: one that can be seen, and the largest of those. The others stand still in the file and can be given the same animation, see below. Two objects count as equal only when their clips move the same meshes and would get exactly the same keys, so the animations always fit. Objects that are parts of one character, such as its two hands, always have their own animations.

Objects with the same clips but other meshes, for example the front and back doors of a car, have their own animations as well, until the file has 10,000 tracks. From there on they also share, and the log lists them separately. Without that limit, one prefab of Among Us 3D would have more than 98,000 tracks instead of 11,139, most of them for gloves.

## How exact it is

Blender ignores the slopes of glTF curves, so animations are written with straight lines between their keys. There are as many keys as it takes to stay within these limits, compared with the exact curves of the game:

| | Largest error |
|---|---|
| Position | 0.2 mm in the scene, also below an object that a clip makes larger. Hundreds of meters away from the parent, up to a millionth of the distance |
| Rotation | 0.05 degrees for each bone |
| Scale | 0.0005, and less for objects that are smaller than 1. Above 1,000, half a millionth of the scale |
| Blend shape | 0.1 % |

Far away and at large scales, the game itself only has about seven digits. A smaller limit would add nothing but keys for rounded digits.

glTF turns along the sphere between two keys and Blender in a straight line. The rotation limit holds for both. Steps stay steps: a value that jumps gets a second key one millisecond before the jump, which Blender keeps apart at every usual frame rate.

## In Blender

Tried with Blender 5.1. File > Import > glTF 2.0 opens the files without any special options. Two details of the files are only there because of this importer, and other programs ignore them:

- Blender turns the parent of a skeleton into an armature. When that object has a scale, as after many imports from FBX, Blender moves everything that hangs on a bone and is not skinned: the heads of some characters were 2.7 m above their bodies. So such a skeleton gets a parent of its own without a scale, named like the object with ` (armature)` at the end. Skeletons that start at a root object get one too, because Blender would join all of them to one armature.
- Blender takes the original pose of a bone from its bind matrix, but only when the parent of the bone has one as well. When several meshes share a bone, it takes the matrix of the last mesh. So the last mesh of each armature names all bones of it, also those without vertices. Without this, a monster of Lethal Company was up to 65 cm off.

Working with the files:

- After the import, the first animation is active. All others are in the NLA editor, one track for each animation.
- To see another one, select the armature and choose the action in the Action Editor. An animation can also move objects outside of the armature and blend shapes, each with its own slot of the same action. To switch all of them at once, turn on **Animation UI** in the preferences of the glTF add-on before the import. The Dope Sheet then has a list of all animations in its sidebar, on the glTF tab.
- To animate one of several equal characters, select its armature, choose the action of the character that has it, and then its slot. Blender does not choose the slot by itself, because it is named after the other armature.
- To remove hidden outfits, use Select > Select Pattern with `*(hidden)*` and delete.
- Bones in Blender have no scale in their original pose. When the bones of one mesh were bound at different or uneven scales, the vertices between them are a little off: 2 cm on a rat of 0.94 m in Shift At Midnight Demo, and 7.6 mm on a character of 1.4 m that was made to test this. The files themselves are right.
- Files with many skinned meshes take Blender long to import. One with 95 of them needs four minutes, and one with 359 was not finished after ten.

## What the log says

Nothing is left out silently. After each file there is one line for each kind of finding and its reason, with the number and a few names. For example, from Content Warning and Scam With Your Friends:

```
'Player.glb': 2 clips are left out because there are no curves: Dmg_0, Hands_Neutral
'Shotgun.glb': 4 animated objects have no animations of their own because an equal object has the same ones: Pink Shotgun, Blue Shotgun, Green Shotgun, Void Shotgun
'Ear.glb': 1 skinned mesh stands still because the clips move a copy of the skeleton: EarMesh
```

Once per export, the log also has the number of clips that no object of the game names. Scripts can play those on any object, so they are in no file.

If a file with characters cannot be written, it is exported as with the setting off, and the log says why.

## What is not supported

- **Humanoid clips.** They have muscle values instead of bone rotations. They are left out, and the characters keep their skeletons and skins.
- **Root motion of an avatar with a root node.** The import settings of a model can name a bone as the root node. The movement of the whole character is then stored a second time, apart from the bones. The bones move as their own curves say, and the log lists the clips where the other movement is lost. Whether the game takes the movement away from the bone in return was not measured. Among the tested games, only a dog in Shift At Midnight Demo has such an avatar, and its clips stay in place.
- **Characters that scripts move.** In some games the clips move an invisible second skeleton, and a script copies its pose to the visible one. The clips are in the file and move the second skeleton, but the character stands still. Nothing in the game's files says that the two belong together, so this is only reported.
- **Optimize Game Objects.** Unity can remove the bones of a character from the hierarchy when it imports a model. Such a character is exported as it was modelled, usually with its arms stretched out, without a skeleton and without animations.
- **Bones below different root objects of a scene.** glTF needs a common parent. The mesh keeps its pose from the game, without a skeleton.
- **Everything that glTF has no place for:** animated materials, sprites, script fields, and objects that are turned on and off.
- **Clips from before Unity 4.3**, apart from legacy clips.
- **Limits.** One file has at most 100,000 tracks and 256 MB of keys. Beyond that, whole objects lose their clips, those that move nothing visible first. No file of the tested games comes near this.

## Validation

Tested with exports of four games, the characters of five more, a small Unity 2022.3 project made for this, and Blender 5.1.2 without its window. Errors are the largest distance of any vertex from where it belongs, in percent of the size that the meshes of the file have together at that moment.

### What is in the files

| | Among Us | Among Us 3D | Content Warning | Scam With Your Friends |
|---|---|---|---|---|
| Unity | 2022.3.44 | 2022.3.62 | 6000.0.67 | 6000.3.26 |
| GLB files | 1,193 | 4,687 | 1,515 | 1,904 |
| Skinned meshes with a skeleton | 0 | 1,108 | 53 | 992 |
| Animations | 97 | 1,784 | 461 | 355 |
| Tracks | 390 | 174,443 | 7,428 | 22,801 |
| Most tracks in one file | 161 | 20,776 | 1,384 | 6,886 |
| Export with the setting off | 19 s, 51 MB | 626 s, 6,700 MB, one file missing | 73 s, 1,020 MB | 81 s, 930 MB |
| Export with the setting on | 21 s, 51 MB | 494 s, 2,180 MB | 58 s, 660 MB | 81 s, 650 MB |

The times are for the GLB files alone, from single runs on a busy computer. The files are smaller with the setting on because equal meshes are stored once. Among Us 3D needed 6.4 GB of memory with the setting on. The run with the setting off had 12.9 GB, and one prefab did not even fit into that.

The largest scene and the largest prefab of Among Us 3D:

| | Setting off | Setting on | Animations | Tracks |
|---|---|---|---|---|
| Scene PolusPoint, 52 of 824 skinned meshes are shown | 622 MB | 200 MB | 203 | 20,776 |
| Prefab XRRig_Gameplay, 359 skinned meshes | 174 MB | 64 MB | 123 | 11,139 |
| Prefab UI_TransitionSpace, 95 skinned meshes | 748 MB | 19 MB | 42 | 4,234 |

If every object had its own animations, XRRig_Gameplay alone would have 410,000 tracks. The three files took 53, 62 and 28 seconds.

### Against Unity

The test project has objects for every special case and plays its clips in a built game, which writes down where every node and vertex is.

- All 15 clips without humans, in the prefab files and in the scene file: vertices at most 0.8 mm off, nodes at most 0.7 mm and 0.09 degrees, on characters of 1.4 m. With root motion, one clip is 1.4 mm off at the end of an arm, because the root turns as well.
- Bones that are missing, repeated, mirrored, turned or below another root object, and meshes with one bone or none: at most 0.003 mm.
- 8 characters of Content Warning in 21 clips and rest poses that Unity 6000.0 played: vertices at most 1.8 mm, or 0.055 % of the size.

### Against the raw data of the games

Every clip in every file with a skinned mesh, at 2 to 9 times, compared with an evaluation of the raw curves, bones and bind matrices that was written separately and only shares the reading of the game files with the exporter:

| | Files | Clips | At rest | In clips |
|---|---|---|---|---|
| Animal Company | 128 | 308 | 0.019 %, see below | 0.145 % |
| Among Us 3D | 163 | 1,563 | 0.0002 % | 0.059 % |
| Content Warning | 39 | 337 | 0.0001 % | 0.092 % |
| Gorilla Tag | 64 | 564 | 0.013 % | 0.146 % |
| Lethal Company | 58 | 641 | 0.0005 % | 0.116 % |
| MR DONALD Demo | 17 | 356 | 0.0011 % | 0.153 % |
| Scam With Your Friends | 22 | 317 | 0.0001 % | 0.152 % |
| Shift At Midnight Demo | 120 | 5,522 | 0.0053 % | 0.106 % |

The 0.019 % and 0.013 % belong to small objects that stand hundreds of meters away from the origin, where the numbers themselves are that coarse. Two files of Animal Company have a hidden mesh whose bones are all gone. The export leaves it at its object. By the rule for single missing bones, the game would show it at the origin of the scene, but nobody measured that.

### In Blender

Blender's importer has its own idea of skeletons, so its rules were calculated for all 589 files of these games that have a skeleton, with 3,279 skinned meshes and 265,000 others. The bones of a mesh have to agree about the place of every vertex, and nothing that hangs on a bone may move. That holds everywhere, apart from the rat above and one pair of hands in MR DONALD Demo, whose thumbs are 1.2 mm off because two meshes were made in different poses.

400 of these files, with 11,824 meshes, were then loaded in Blender itself, at rest and at two times of up to two clips. Blender agrees with the calculation: apart from the rat, no vertex is more than 0.02 % of the size away from its place in the file.

Some of the files were also played in all of their clips, and compared with the raw data:

| | Files | At rest | In clips | In clips, without a reset between them |
|---|---|---|---|---|
| Content Warning | 39 | 0.0001 % | 0.091 % | 0.091 % |
| Scam With Your Friends | 7 | 0.0003 % | 0.144 % | 0.144 % |
| Among Us 3D, players and controllers | 6 | 0.0000 % | 0.055 % | 0.055 % |

### With the setting off

The GLB files of all four games are byte-equal to those from before this feature, except for two bug fixes that are not behind the setting: scenes keep the position, rotation and scale of their root objects, and vertices without a stored weight follow their one bone.

A third bug fix makes no difference in these four games: triangles are no longer missing when a tangent at one of their corners has no direction. Three scenes of Gorilla Tag, City, Metropolis and Bayou, lacked 206,016 of their 3,538,386 triangles because of that, among them the water of the city.
