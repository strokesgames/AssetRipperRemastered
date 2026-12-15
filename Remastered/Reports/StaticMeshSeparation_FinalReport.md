# Static Mesh Separation: final report

> Written in October 2026, when the feature was finished on AssetRipper 2.0.0 and .NET 10. The file list and the build commands below are from that time; current build instructions are in the [README](../../README.md#building-from-source).

This report covers reimplementing AssetRipper Premium's **"Enable Static Mesh Separation"** in the open-source AssetRipper codebase. The measured Unity behavior and the full behavioral spec are in `StaticMeshSeparation_Spec.md` next to this file.

## 1. Clone location

The repository root (the `AssetRipper` checkout).

- Upstream HEAD `beeb50ee1` (AssetRipper 2.0.0, `AssetRipper.slnx`). All changes are uncommitted working-tree changes.
- The Premium reference build was never modified. Its newest file is dated 2026-07-24. Premium was only ever run from a separate copy.

## 2. Files changed

New, in `Source/AssetRipper.Processing/StaticMeshes/`:

| File | Purpose |
|---|---|
| `StaticMeshSeparationProcessor.cs` | `IAssetProcessor`. Gathers static batched renderers, groups them by cleaned GameObject name, reconstructs them one combined mesh at a time, clusters equal geometry into "boxes", reuses original meshes or creates new ones, rewires renderers, and removes unused combined meshes. |
| `StaticMeshReconstructor.cs` | Recovers one renderer's local mesh from a combined mesh (inverse transform, normals/tangents, mirroring, tangent handedness, lightmap UVs, realtime-GI UV2, submeshes). |
| `StaticMeshComparer.cs` | Instance-to-instance equivalence and instance-to-original matching (index correspondence, tolerances, sampled pre-check). |
| `AffineTransform.cs` | Double-precision affine math (Unity `TRS`, inverse, normal transform). |
| `GameObjectNameCleaner.cs` | `Name (1)` / `Name(Clone)` → `Name`. |
| `ReconstructedMesh.cs`, `StaticBatchedRenderer.cs` | Small records. |

Modified upstream files:

| File | Change |
|---|---|
| `Source/AssetRipper.Export.UnityProjects/ExportHandler.cs` | At the existing `//Static mesh separation goes here` hook: `if (Settings.ProcessingSettings.EnableStaticMeshSeparation) yield return new StaticMeshSeparationProcessor();` (before `LightingDataProcessor`). |
| `Source/AssetRipper.GUI.Web/Pages/Settings/SettingsPage.cs` | The checkbox is no longer disabled in the free build. The setting `ProcessingSettings.EnableStaticMeshSeparation` already existed upstream, defaulting to `true` like Premium. |
| `Source/AssetRipper.SourceGenerated.Extensions/MeshExtensions.cs` | `IsCombinedMesh` matches Unity's real names (`Combined Mesh (root: scene) 3`). `CalculateMeshMetric` covers every triangle submesh, and is robust to line/point submeshes, bad ranges and incomplete primitives. `MeshLodInfo` gets one level per submesh on Unity 6.2+, without which Unity cannot read the indices. |
| `Source/AssetRipper.SourceGenerated.Extensions/CompressedMeshExtensions.cs` | `SetUV` no longer drops UV1 when UV0 is absent: it uses `UVInfo` on Unity 5+, and a zero-filled UV0 before Unity 5. Before Unity 5, `SetFloatColors` stores 32-bit RGBA, which fixes corrupted colors when alpha < 0.5. |

New tests: `Source/AssetRipper.Export.Tests/StaticMeshes/{StaticMeshSeparationTests,StaticBatchingSimulator,StaticMeshHelperTests}.cs` and `Source/AssetRipper.GUI.Web.Tests/SettingsPageTests.cs`. Three tests were added to `Source/AssetRipper.SourceGenerated.Extensions.Tests/CompressedMeshTests.cs`.

## 3. Feature architecture

```
ExportHandler.GetProcessors()
  ... EditorFormatProcessor
  StaticMeshSeparationProcessor            (only if ProcessingSettings.EnableStaticMeshSeparation)
  LightingDataProcessor                    (needs the separated meshes for its UvMesh references)
  ...
```

`StaticMeshSeparationProcessor.Process`, which logs instead of throwing:

1. **Gather** (single `FetchAssets` pass): meshes, MeshFilter/MeshCollider mesh reference counts, and every renderer with `m_StaticBatchInfo.subMeshCount > 0` (or `m_SubsetIndices` before 5.5). Each one also needs a GameObject, MeshFilter, Transform and combined mesh.
2. **Group by cleaned GameObject name.** Log `Found N meshes combined into static batches`.
3. **Per combined mesh:** decode it once, then for each of its renderers call `StaticMeshReconstructor.TryReconstruct` and cluster the result into its name group. Clustering uses a signature bucket, then `StaticMeshComparer.AreEquivalent`. The decoded combined mesh is released before the next one.
4. **Per group** (Premium's log lines: `Attempting to recreate X from N instances` / `Separated instances of X into K boxes`), for each box:
   - find an original mesh: same name first, then identical structure; `StaticMeshComparer.MatchesExistingMesh`;
   - otherwise create `X` in the processed collection "Separated Static Meshes" (`FillWithCompressedMeshData`);
   - rewire each member: `MeshFilter.m_Mesh`, reset `m_StaticBatchInfo` / `m_SubsetIndices`, clear `m_StaticBatchRoot`, mark the GameObject static.
5. **Cleanup:** combined meshes whose every reference was separated, and any half-created mesh, go into a `DeletedAssetsInformation`, so they are not exported.

## 4. Inferred Premium behavior

Premium's key is rejected ("Invalid access key found... Premium features disabled"), so no new Premium "ON" runs were possible, and no Premium code was decompiled. The behavior below was inferred from Premium's July 2026 logs and exports, an exact input/output pair (*Content Warning*, unchanged since 2026-07-11), and the vendor docs. Premium's log strings match the pre-Premium GPL processor in this repo's history word for word.

- Runs after Editor Format Conversion and before Lighting Data. Setting `EnableStaticMeshSeparation`, default on.
- Groups renderers by cleaned GameObject name. Instances with equal reconstructed geometry share one mesh ("boxes"), even across scenes.
- Reuses an existing game mesh with the group's name when the geometry matches. Otherwise it creates `Assets/Mesh/<name>.asset` (compressed mesh).
- Sets `m_StaticBatchInfo` to (0,0). Removes combined meshes that no longer have users.
- Quirks: submesh AABBs stay in world space; the renderer's lightmap scale/offset stays baked into UV1, so it is applied twice; identical vertices are welded; a single-renderer combined mesh is left unseparated.

## 5. Implementation details

Every step reverses a rule that was **measured** on 5 Unity versions (2021.3.45f2, 2021.3.58f1, 2022.3.62f3, 6000.0.79f1, 6000.2.6f2). The test builds were made twice, with static batching ON and OFF, so the OFF build is exact ground truth.

- **Transform:** `M = inverse(batchRoot) · localToWorld`, built from the Transform hierarchy in double precision with Unity's TRS (shear included). Positions use `M⁻¹`, normals use `Mᵀ` then renormalize, tangent xyz uses `M⁻¹` then renormalizes.
- **Mirroring** (det M < 0): each triangle submesh's index list is reversed back. Tangent `w` is kept before 2022 and negated back from 2023, which includes Unity 6. For 2022.x, the handedness implied by UV0 decides, with negate as the fallback. The version is the one the game was built with (`OriginalVersion`).
- **Lightmaps:** `uv1 = (uv1 − ST.zw) / ST.xy` using the renderer's `m_LightmapTilingOffset`; the renderer keeps its ST. A UV1 that equals UV0 afterwards was synthesised by Unity for UV0-lightmapped meshes and is dropped.
- **Realtime GI:** UV2 of renderers with a realtime lightmap (`m_LightmapIndexDynamic` < 0xFFFE) is the build's per-renderer Enlighten data, so it is dropped.
- **Submeshes and vertices:** only the renderer's vertex range `[min, max]` is kept, so original vertex order and count are preserved; vertices are not welded. Submesh bounds are recomputed in local space.
- **Deduplication:** topology must match exactly. Attributes are compared with tolerances derived from the float error of the world-space data and the transform's condition number; NaN equals NaN. 16 sampled vertices are checked before a full comparison.
- **Original reuse:** the name lookup comes first, then any mesh with the same (vertex count, index count, submesh count). Matching pairs vertices through the index buffers, so an original with unbatched submeshes or extra vertices is still recognised. The vertex channels must be identical, except where batching provably removed one: a UV1 dropped as a copy of UV0 (the original's UV1 must then equal UV0), a realtime-GI UV2, and white filler colors. An exception applies only if it holds for every instance sharing the mesh, and an exact-channel original is preferred.
- **Robustness:** a failure for one renderer leaves that renderer on its combined mesh and is logged. Any unexpected exception aborts only the separation, never the export.

## 6. Tests added

48 test methods (78 test cases). They run against a `StaticBatchingSimulator` that reproduces Unity's measured batching: world transform, mirroring, tangent negation per version, lightmap ST baking, synthesised UV1, realtime-GI UV2, additional vertex streams with white filler, and the material-count limit.

- `StaticMeshSeparationTests` (35 methods): sharing, naming, original reuse (by name, by structure, with unbatched submeshes or a vertex offset, after realtime GI, with white filler colors), rejection of variants with extra channels, preference for exact-channel originals, the lightmap UV1 rule (also across a box), mirroring and the tangent policy per version (including tangents that contradict UV0), lightmap UVs, skewed hierarchies, batch roots, `m_SubsetIndices` (Unity 5.4), local submesh bounds, cross-scene sharing, combined-mesh deletion and retention, invalid data, export output, and the setting gate and its default.
- `StaticMeshHelperTests` (7): name cleaning, combined-mesh names, mesh metrics (all submeshes, lines first, incomplete triangles), and `MeshLodInfo` on 6.2.
- `CompressedMeshTests` (+3): UV1 without UV0 on Unity 5+ and before 5; low-alpha colors before 5.
- `SettingsPageTests` (3): the checkbox is enabled and reflects the setting; the other Premium checkboxes stay disabled.

## 7. Test and validation results

- Full test suite (`dotnet test AssetRipper.slnx`): **607 passed, 0 failed.** That is 248 in AssetRipper.Tests, including the 78 new cases, 9 in GUI.Web.Tests, and the rest unchanged.
- Clean build (`--no-incremental`): **0 errors.** The only 2 warnings are upstream `#warning TODO` directives, identical to a clean build of pristine upstream HEAD.
- AOT publish: 6 trim/single-file warnings, all in third-party libraries (ICSharpCode.Decompiler, SwaggerThemes, SharpGLTF), none in AssetRipper code.
- Two independent code reviews with adversarial verification found 15 and then 8 issues, all low/medium. All are fixed and covered by tests.
- **Ground truth, round 1** (7 scenes × 81 renderers × 5 versions): 403/405 renderers are mesh-exact. The two misses are `TwoMat B` on 2021.3.x, where Unity dropped a submesh at build time.
- **Ground truth, round 2** (21 renderers × 3 versions): 14/21 on 2021.3, 17/21 on 2022.3 and 6000.2. All misses are documented build-time losses: realtime-GI UV2 when the original mesh is not in the build, and merged additional-stream colors.
- **Unity Editor import** of the exported projects (5 + 3 versions): **0 problems.** The only allowed differences are the build-time losses above.
- **Content Warning vs Premium 1.3.14:** 53/54 renderers are geometry-identical, and the same original meshes are reused. The remaining one is `Base`, which Premium leaves batched (quirk) and we separate exactly.
- **Primary content (GLB):** 6/7 scenes are triangle-identical to the unbatched truth. `SB_Materials` differs only by `TwoMat B` and by `BaseVertex A/B`. The latter is a pre-existing upstream glTF exporter issue (it ignores `SubMesh.BaseVertex`) that affects the *truth* export, not the separated meshes.
- **Separation OFF:** the export is file-identical to the untouched build, once GUIDs and timestamps are normalised.
- **Published exe** (final build): it launches and exports headless. Round 2 on 6000.2: 17/21, same as above. *Content Warning*: same result as above, and the log reads `Separated 54 static batched renderers, using 35 new meshes and 8 existing meshes. 8 unused combined meshes were removed.`

## 8. Commands and output

Build (repo root):

```
dotnet build AssetRipper.slnx
dotnet test AssetRipper.slnx --no-build
```

Publish (PowerShell, from the repo root; at the time the repository needed .NET SDK ≥ 10.0.401, installed separately, and `vswhere` on PATH for native AOT; it now needs the .NET 11 SDK):

```
$env:DOTNET_ROOT = "<.NET SDK 10.0.401+ install folder>"
$env:PATH = "$env:DOTNET_ROOT;${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"
cd Source\AssetRipper.GUI.Free
dotnet publish -c Release -r win-x64
```

Final executable (relative to the repo root):

`Source/0Bins/AssetRipper.GUI.Free/Release/win-x64/publish/AssetRipper.GUI.Free.exe`

It needs the `capstone.dll` next to it. The `.pdb` files in that folder are optional debug symbols. Static mesh separation is on by default, as in Premium, and can be turned off with **Settings → Enable Static Mesh Separation**.

## 9. Known remaining differences

Deliberate differences from Premium; each is correct against the ground truth:

- UV1 has the lightmap ST removed. Premium keeps it baked.
- Submesh AABBs are in local space. Premium leaves them in world space.
- No vertex welding (Premium welds).
- Single-renderer combined meshes are separated (Premium skips them).
- Originals are also matched by structure, not only by name.
- Mirrored instances are handled. Premium's behavior there could not be observed.

Not recoverable from a batched build (Unity removes the data):

- submeshes beyond the renderer's material count;
- the original UV2 of realtime-GI renderers;
- per-renderer additional vertex streams, which stay baked as colors. Batch members without a stream keep white filler colors when their original mesh is not in the build. Both cases render identically.

Approximations:

- For 2022.x builds, tangent handedness of mirrored instances comes from UV0. 2022.1/2022.2 were not measured.
- UV channels with 3–4 components lose z/w in *generated* meshes (`MeshData` is 2D, same as Premium). Reused originals keep everything.

Premium comparison limits: Premium rejects its key, so it could not be re-run on the controlled test builds. Its behavior was compared only on existing July outputs (*Content Warning* exactly; *LethalApe* and *Scary Baboon* output-only).
