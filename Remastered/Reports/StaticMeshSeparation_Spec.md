# Static Mesh Separation: behavioral specification

This spec covers (a) what Unity's build-time static batching does (measured), (b) what AssetRipper Premium 1.3.14's "Enable Static Mesh Separation" does (observed), and (c) what our open-source implementation does. Where (c) deliberately deviates from (b), the reason is given.

## Evidence base

| Source | What it gives |
|---|---|
| Controlled Unity builds, round 1: 2021.3.45f2, 2021.3.58f1, 2022.3.62f3, 6000.0.79f1, 6000.2.6f2 | Each project was built twice, with static batching ON and OFF. The OFF build is exact ground truth for every batched renderer. 7 scenes, 81 renderers per version. |
| Controlled Unity builds, round 2: 2021.3.58f1, 2022.3.62f3, 6000.2.6f2 | Mirrored multi-submesh objects, lightmapping through UV0, realtime GI, additional vertex streams, and one mesh in two scenes. 6 scenes, 21 renderers per version. |
| Premium 1.3.14 July export of *Content Warning* (Unity 6000.0.67f1) | The game is unchanged since 2026-07-11, so this is an exact input/output pair: 54 batched renderers. |
| Premium July exports of *LethalApe* and *Scary Baboon* | Output only (the inputs are gone): 2,467 groups, lightmapped scenes. |
| Premium logs (5 runs, 2,843 groups) | Processing order, log messages, grouping keys and box counts. |
| `docs/articles/PremiumFeatures.md` | The vendor's description of the feature. |
| This repo's git history (`0ed3fccab^`, GPL, removed 2023-11-12) | The pre-Premium open-source processor. Premium's log strings match it word for word. |

The Premium build currently rejects its `premium-access.key` ("Invalid access key found... Premium features disabled"), so new Premium "ON" outputs could not be produced. Behavioral evidence for Premium therefore comes from its July outputs, its logs and its docs. No Premium code was decompiled.

## A. Unity build-time static batching (measured)

1. Each batched renderer's MeshFilter points to a shared `Combined Mesh (root: scene)[ N]`. The renderer's `m_StaticBatchInfo {firstSubMesh, subMeshCount}` (Unity ≥5.5) or `m_SubsetIndices` (Unity <5.5) selects its submeshes. `m_StaticBatchRoot` is null for build-time batches.
2. **Positions:** `p_combined = W · p_local`, where `W` is the renderer's localToWorld. With a batch root `B`, it is `B⁻¹·W`. The full affine matrix is used, including shear from non-uniformly scaled parents.
3. **Normals:** inverse-transpose of W, then renormalised. **Tangents:** xyz uses W's linear part and is renormalised.
4. **Mirrored transforms (det < 0):**
   - Each submesh's index list is **reversed** (all 5 versions).
   - Tangent `w` is **negated** in 2022.3.62f3, 6000.0.79f1 and 6000.2.6f2, but **not** in 2021.3.45f2 or 2021.3.58f1.
5. **Lightmap UV1:** the renderer's `lightmapScaleOffset` is baked in: `uv1_c = uv1·ST.xy + ST.zw`. The renderer still stores the real ST.
6. Every other channel (uv0, uv2–uv7, colors) is copied unchanged, and vertex formats are preserved.
7. Batches contain only meshes with identical vertex layouts. Each renderer's vertices form one contiguous block `[min index, max index]`.
8. Only `min(materials, subMeshCount)` submeshes are batched. Extra materials are clamped away in the build, and unbatched submeshes (and their exclusive vertices) are lost.
9. Not batched:
   - disabled renderers;
   - inactive objects;
   - non-static objects;
   - lone renderers in 2021.3 and 6000.2 (2022.3 batches some singletons, and 6000.0.67 left a single-renderer combined mesh in *Content Warning*).

Applying rules 2–5 in reverse reproduces the ground truth exactly for **403/405** round-1 renderers across the five versions (positions ≤1e-6, ≤4.5e-4 at 10 km from the origin; every other channel and every index exact). The two exceptions are `TwoMat B` on both 2021.3 builds, the physically unrecoverable rule-8 case.

Round-2 builds added:

10. Mirrored **multi-submesh** instances: each submesh's index list is reversed independently.
11. A lightmapped mesh **without UV1** is lightmapped through UV0, and Unity then **synthesises** `UV1 = UV0·ST.xy + ST.zw` in the combined mesh (exact).
12. **Realtime GI (Enlighten):** for renderers with a realtime lightmap (`m_LightmapIndexDynamic` ≠ 0xFFFF), UV2 of the combined mesh is **replaced** by Unity-generated realtime lightmap UVs, which differ per renderer. They are not an affine function of the original UV2, so the original UV2 cannot be recovered from the combined mesh.
13. `additionalVertexStreams` (e.g. per-renderer vertex colors) are **merged** into the combined mesh. Batch members without a stream get white (1,1,1,1) filler colors, and the renderer's stream reference is cleared in the build.
14. Instances of one mesh in **different scenes** go into different combined meshes. Nothing links them except identical local geometry.

## B. Premium 1.3.14 behavior (observed)

1. **Pipeline position:** after "Editor Format Conversion", before "Lighting Data Assets". Setting `Processing.EnableStaticMeshSeparation`, default `true`.
2. **Log messages:**
   - `Separate Static Meshes`
   - `Found N meshes combined into static batches` (N = number of name groups)
   - per group: `Attempting to recreate <name> from <k> instances`, then `Separated instances of <name> into <b> boxes`
3. **Grouping:** by the cleaned GameObject name. The `(Clone)` text and the trailing `(N)` copy suffix are removed and the result is trimmed. Across 2,843 groups, no group name carries a ` (N)` suffix.
4. **Boxes:** within a group, instances with equal reconstructed geometry share one mesh, even across scenes.
5. **Original mesh reuse:** when an existing game mesh *with the group's name* matches geometrically, it is reused. In *Content Warning*, 18 of 53 renderers were re-pointed to original meshes. Premium picked the matching render mesh, not the MeshCollider's mesh.
6. **Generated meshes:**
   - in a processed collection;
   - `m_Name` = group name; file `Assets/Mesh/<name>.asset`, with `_N` suffixes on name collisions;
   - written with `FillWithCompressedMeshData`: `m_MeshCompression: 1`, Keep* = 1, 24-bit quantisation, `CookingOptions 30`, OptimizationFlags −1;
   - exact-duplicate vertices are welded (e.g. 941 → 925) in first-occurrence order.
7. **Rewiring:**
   - `MeshFilter.m_Mesh` → new or original mesh;
   - `m_StaticBatchInfo` → (0,0);
   - transform, materials, lightmap index/ST and static flags (`4294967295`, set earlier by EditorFormatConverter) are left unchanged.
8. **Combined meshes** that no longer have users are removed from the export (7 of 8 in *Content Warning*).
9. **Quirks:**
   - (a) Submesh `localAABB` is copied from the combined mesh, so it is in world space. The mesh-level `m_LocalAABB` is correct.
   - (b) **Baked lightmap UVs are kept:** 55 of 60 single-user generated meshes in *LethalApe* have UV1 inside their renderer's ST rectangle, so the ST is applied twice in the editor. Shared meshes reuse one instance's lightmap UVs for all members.
   - (c) A combined mesh with a single renderer is left unseparated (*Content Warning* `Utopia/Base`), even though reconstruction matches the original exactly.
   - (d) Behavior for mirrored instances could not be observed (none in the reference data).

## C. Our implementation

The processor is `AssetRipper.Processing.StaticMeshes.StaticMeshSeparationProcessor`. It is wired at the existing `//Static mesh separation goes here` hook, gated by `ProcessingSettings.EnableStaticMeshSeparation` (default true), and the GUI checkbox is now enabled in the free build.

**Same as Premium:** B1–B5 (with the extension below), B6 naming, collection and compressed writer, B7 and B8.

**Deliberate differences** (each one is correct against the Unity ground truth):

| # | Premium | Ours | Why |
|---|---|---|---|
| D1 | Keeps baked lightmap UV1 (B9b) | Un-applies `uv1 = (uv1−zw)/xy` using the renderer's ST | Restores the original UV1 exactly, gives correct lightmaps in the editor, and lets lightmapped instances deduplicate. |
| D2 | Submesh AABB in world space (B9a) | Recomputed in local space | Correctness. |
| D3 | Welds identical vertices | Keeps the original vertex block | Bit-for-bit vertex count and order of the source mesh; verified identical to the unbatched build. |
| D4 | Skips single-renderer combined meshes (B9c) | Separates them | Verified exact against the original on *Content Warning*. |
| D5 | Original-mesh lookup by name only | Name candidates first, then any existing mesh with identical structure and geometry | "If the original mesh exists in the game files, it's used" regardless of naming (e.g. built-in `Cube`). |
| D6 | Mirrored instances: unknown | Undoes index reversal. Tangent `w`: kept before 2022, negated back from 2023 (incl. Unity 6), and for 2022.x decided by the handedness implied by UV0 (fallback: negate). Uses the version the game was built with (`OriginalVersion`). | Rule A4. 2022.1/2022.2 were not measured. |
| D7 | — | `m_StaticBatchRoot` honoured | Rule A2. |
| D8 | — | A UV1 that equals UV0 after un-baking (rule A11) is dropped | Restores the original channel set exactly (verified). |
| D9 | Shared writer bugs: `CompressedMesh.SetUV` dropped UV1 when UV0 was absent; before Unity 5 vertex colors with alpha < 0.5 were corrupted | Fixed: per-channel `UVInfo` layout (zero-filled UV0 before Unity 5); colors stored as 32-bit RGBA | Lightmap UVs and colors survive the writer. |
| D10 | — | UV2 of realtime-GI renderers (rule A12) is dropped, because it is the build's per-renderer Enlighten data | Instances deduplicate again and can reuse the original mesh, which brings back the real UV2 (verified on round 2: 2022.3 and 6000.2 reuse the original). |
| D11 | — | Original meshes match through the index buffers, so an original with unbatched submeshes (rule A8), or whose batched vertex range starts later, is still reused | Rule A8 only removes data from the batch; the original is exactly what the renderer used. |
| D12 | Channel presence must match exactly | An original must have exactly the instance's vertex channels, except for channels batching provably removed: a UV1 dropped as a copy of UV0 (the original's UV1 must then equal UV0), a UV2 replaced by realtime GI, and white filler colors. An exception applies to a box only if it holds for every member, and an original with exactly the same channels is preferred. | Rules A6, A11–A13. Prevents a variant (e.g. a vertex-painted copy) from replacing the original, and keeps the lightmap layout. |

**Robustness and resources:** an exception inside the processor is logged and the export continues with the renderers that were not separated. Each combined mesh is decoded once and released before the next one, so memory holds one reconstruction per distinct geometry instead of every decoded combined mesh. Comparisons reject most non-matches cheaply: instances are compared on 16 sampled vertices first, and candidate originals are filtered by their submesh index counts before they are decoded and by their first indexed vertices before every vertex is paired. Values that are NaN in both meshes compare equal, non-finite coordinates do not affect tolerances, and the normal/tangent tolerance grows with the condition number of the instance's transform (half-precision normals on stretched objects).

**Known unrecoverable cases:**
- Submeshes not included in the batch (rule A8), unless the original mesh is still in the game files.
- Realtime-GI UV2 (rule A12): dropped; restored only when the original mesh is reused.
- Merged additional vertex streams (rule A13) stay baked into the painted instances, and batch members without a stream keep the white filler colors when their original mesh is not in the game files. Both render identically.
- UV channels with 3–4 components lose z/w in generated meshes (`MeshData` is 2D; same as Premium). Reused original meshes keep everything.
- Mirrored instances whose tangents contradict UV0, in 2022.x builds only (the heuristic of D6 is used there).
