# Shader Decompilation (beta)

> **Beta.** Shader Decompilation and Shader Graph Reconstruction are beta features. They are off by default, and with both off every export is exactly the same as before. Decompiled shaders compile, but they are rebuilt from compiled programs and can still render differently from the original. Report problems with the shader recovery report attached.

Unity games ship their shaders compiled: ShaderLab state (passes, tags, blending, stencil, properties) plus one compiled program per graphics API and keyword variant. AssetRipper exports them as dummy shaders by default: the properties and fallback are kept, but the shader code is a generic opaque surface shader, so every material looks the same. AssetRipper once had a shader decompiler and removed it in October 2025, closing the bug reports that went with it.

Shader Decompilation (Beta) brings decompilation back as an option, for Direct3D 11 (DXBC and DXIL), Vulkan, OpenGL ES, OpenGL Core and Metal programs. With it on, each shader is exported as ShaderLab with HLSL rebuilt from the shader's compiled programs, so materials keep their real shading, and each compute shader with Direct3D kernels is exported as a `.compute` source file. Any shader that cannot be decompiled is exported as the same dummy shader as before, and any compute shader that cannot be decompiled as the same asset as before, so turning the option on never makes one worse.

## Using it

**Settings page.** Shader Decompilation is the **Decompilation (Beta)** option of AssetRipper's **Shader Export Format** on the General tab. Upstream's free edition has that option too but exports dummy shaders for it, because its decompiler is part of AssetRipper Premium; here it runs this decompiler. Shader Graph Reconstruction is a checkbox on the **Additional Features** tab, together with the other features AssetRipperRemastered adds. Both tabs belong to one form, so **Save** keeps the settings of both.

| Setting | Default | Effect |
|---|---|---|
| Shader Export Format: Decompilation (Beta) (`ShaderExportMode`: `Decompile`) | Dummy Shader | Shaders are exported as decompiled ShaderLab with HLSL instead of dummy shaders, with a dummy shader fallback per shader, and the export writes the shader recovery report. The other formats (Dummy Shader, Yaml Asset) work exactly as before. |
| Shader Graph Reconstruction (Beta) (`EnableShaderGraphReconstruction`) | off | Experimental. For shaders made with Shader Graph (Universal Render Pipeline Lit and Unlit targets), also writes an editable graph rebuilt from the compiled shader, `<shader file> (Reconstructed).shadergraph`, next to the decompiled shader (see [Shader Graph Reconstruction](#shader-graph-reconstruction-beta)). It is not the original graph. Needs the Decompilation (Beta) format; with another format, the setting is ignored with a log warning. |

Both settings apply when the export runs, so a loaded game does not have to be loaded again after changing them.

**Headless and saved settings.** The settings are stored in `AssetRipper.Settings.json` like every other setting (`"Export": { "ShaderExportMode": 2, "EnableShaderGraphReconstruction": true }`; the file stores the format as a number, and 2 is Decompilation). Settings files without the key, or with Dummy Shader, load with dummy shaders and reconstruction off. A settings file that chose Decompilation (`2`), which upstream's free edition exported as dummy shaders, now runs the decompiler.

**MCP.** `settings_update` and the `settings` argument of `export_start` accept both (`ShaderExportMode` with the value `Decompile`). `shader_report` reads the report of the last MCP export or of a folder, and `export_report` has a `shaders` section with its totals (see [McpServer.md](McpServer.md)).

## What the export writes

For every shader asset:

| Case | Written to the `.shader` file | Report `output` |
|---|---|---|
| The shader was decompiled, completely or partly | ShaderLab with one `HLSLPROGRAM` per pass | `Decompiled` |
| Nothing could be decompiled: no supported graphics API, every program unsupported, a decompiler error, or a project for Unity before 5.6 | The dummy shader, exactly as without the option | `DummyFallback` |
| The shader asset holds its own source text (some old or editor-built shaders) | That text, as AssetRipper already does | `Source` |

A shader is decompiled from one graphics API: Direct3D 11 when the game has it, otherwise the first of Vulkan, Metal, OpenGL ES 3, OpenGL Core and OpenGL ES 2 that it has. Whatever the source API, the output is HLSL in Direct3D's conventions, so the exported shaders work in a Windows editor and Unity compiles them for every platform. A shader that is only partly decompiled (for example one pass uses a geometry program, or a few variants fail) is still exported decompiled, because the rest of it is real; the report lists what is missing.

The decompiled ShaderLab keeps the properties with their attributes and defaults, the sub-shader and pass tags, LOD, every render state (blending per render target, depth, culling, stencil with property references, color mask, offset, conservative rasterization), `UsePass`, `GrabPass`, `Fallback`, `CustomEditor`, `CustomEditorForRenderPipeline` and `Dependency`. Each pass has one `HLSLPROGRAM` with:

- `#pragma vertex`, `#pragma fragment` and the shader model of the original programs;
- `multi_compile` and `shader_feature_local` lines rebuilt from the keyword variants the build contains (`multi_compile_instancing` when an instanced variant exists), so Unity compiles the same variants;
- the constant buffers, textures, samplers and buffers of all variants, shared where they are identical, with members at the offsets Unity's metadata records;
- one branch per distinct program pair, selected by the keywords of its variant.

Unsupported instructions are never silently dropped: an instruction the decompiler cannot translate becomes a `// ERROR:` comment at its place in the HLSL, and the stage is reported as partial.

### Compute shaders

For every compute shader asset:

| Case | Written | Report `output` |
|---|---|---|
| At least one kernel was decompiled | `<name>.compute` with a `ComputeShaderImporter` meta file | `Decompiled` |
| Nothing could be decompiled: no Direct3D kernels, every kernel a DXIL program, or every kernel stripped from the build | The compute shader asset (`<name>.asset`), exactly as without the option | `AssetFallback` |

The `.compute` file keeps the asset's GUID and the file ID of its main object, so scenes, prefabs and scripts that reference the compute shader keep working. It has:

- one `#pragma kernel` line per kernel, in the original order, so kernel indices stay the same. Each line defines a kernel macro (`#pragma kernel CSMain DECOMPILED_KERNEL_0`), which Unity sets only while it compiles that kernel;
- `multi_compile` and `multi_compile_local` lines rebuilt from the keyword variants of all kernels (compute shaders have no `shader_feature`);
- the constant buffers, textures, buffers, views and inline samplers of all kernels, shared where they are identical, with members at the offsets Unity's metadata records;
- one branch per kernel program, selected by the kernel macro and the kernel's keywords, with the kernel's `groupshared` memory, `[numthreads(x, y, z)]` and the kernel function, whose parameters are the thread IDs the program reads (`SV_DispatchThreadID`, `SV_GroupID`, `SV_GroupThreadID`, `SV_GroupIndex`).

A kernel whose programs the build stripped gets an empty kernel and is reported as skipped; a kernel program that cannot be converted gets an empty kernel and is reported as failed, and the compute shader as partial.

Kernels are decompiled from the compute shader's Direct3D 11 variant, otherwise from its Direct3D 12 variant (both hold DXBC programs). Kernels of other graphics APIs are reported as not decompiled yet. The selection is per renderer, and a converter for another graphics API only has to be added to the list of compute kernel backends.

## Platforms

| Graphics API | Programs | Status in this beta |
|---|---|---|
| Direct3D 11 / 12 | DXBC (Shader Model 4.0 and 5.0) | Decompiled: vertex, fragment and compute programs |
| Direct3D 11 / 12 | DXIL (Shader Model 6, `#pragma use_dxc`) | Decompiled: vertex and fragment programs, written for Shader Model 5 |
| Vulkan | SPIR-V (SMOL-V compressed) | Decompiled: vertex and fragment programs |
| OpenGL ES 3, OpenGL Core, OpenGL ES 2 | GLSL | Decompiled: vertex and fragment programs |
| Metal | MSL | Decompiled: vertex and fragment programs |
| Direct3D 9, Direct3D 11 feature level 9 | | Not decompiled; dummy fallback |

On every API, geometry, hull and domain programs (and Metal tessellation, mesh and object functions) are not converted: the pass keeps its vertex and fragment programs and is reported as partial. Compute shaders are decompiled from their DXBC kernels (see [Compute shaders](#compute-shaders)); compute shaders with only DXIL, Vulkan, OpenGL or Metal kernels are exported as before.

How each converter works and what it does not cover yet:

- **DXBC** is read instruction by instruction into an intermediate form and written as HLSL. Double precision and shader interfaces are not translated yet; each becomes an `// ERROR:` comment and the stage is partial. Memory instructions are translated on every stage: raw and structured loads and stores, typed view loads and stores, every atomic operation (with and without the original value), append and consume buffers and structured buffer counters, barriers (`sync` with each combination of flags), buffer and view size queries and sample positions, on textures, buffers, views and thread group memory. DXBC only shows some declarations through their use, and they are rebuilt from it: an `imm_atomic_alloc` whose index only feeds the stores of one element is `Append`, an `imm_atomic_consume` whose index only feeds loads is `Consume` (otherwise `IncrementCounter` or `DecrementCounter`, which for an append or consume buffer is marked with an `// ERROR:` line and reported partial, because the declaration then differs); typed views are declared with the component count their uses show: atomics need one, a store pads a value with fewer than four components by repeating its first one (`r0.xyxx` for two, `r0.xyzx` for three), a load of the first lane is taken as one, and a view that is only cleared with a constant gets one (`RWTexture2D<uint>`). In a compute shader, the kernels that only clear or load from a view take the count from the kernels that store computed values to the view of the same name, so a clear kernel declares a view the way the other kernels do; structured elements that signed atomics change are declared `int`; views keep `globallycoherent` and rasterizer ordering, and pixel programs `[earlydepthstencil]`. Unity strips the reflection data, so the members of structured buffer elements are unknown: an element is a struct with one `data` array of dwords of the original stride, which compiles to the same element size and offsets. Loops and conditions around memory writes are written with `[loop]` and `[branch]`, because the compiler cannot unroll or flatten them. A fragment program without outputs (a depth-only pass, or one that only writes views) is a `void` function.
- **DXIL** is read from its LLVM bitcode, its control flow is rebuilt into structured `if`, loops and `switch`, and it goes through the same HLSL writer. Wave, quad, atomic, barrier, sample-position and 64-bit operations and some others are not translated yet (`// ERROR:` comment, stage partial), and double and 64-bit integer math is computed in 32 bits and reported. A loop break from inside a `switch` and multi-level breaks fail the stage with a reason.
- **Vulkan** programs are read from Unity's stage table and SMOL-V, and their SPIR-V is converted to the same intermediate form as DXBC: about 120 opcodes and most of GLSL.std.450, images, structured control flow, and Unity's binding layout. Unity's flip of the y coordinate for Vulkan is removed, and the per-stage constant buffers are merged back into `$Globals`.
- **OpenGL** programs are GLSL text. They are translated to HLSL by a GLSL parser: `mod`, matrix order, texture functions and samplers, bit operations, Unity's multiview and storage buffers. OpenGL compiles with OpenGL's conventions (reversed depth off, texture origin at the bottom, mobile quality paths), and those remain in the code, so depth, shadow and fog code can differ slightly from the Direct3D original. External OES textures (video decoding), images, framebuffer fetch and sampler arrays are not supported; those variants fail with a reason. OpenGL Core and OpenGL ES 2 share the translator but are covered only by unit tests.
- **Metal** programs are MSL text, translated to HLSL by an MSL parser. Function constants are fixed to Direct3D's behavior. Precompiled Metal libraries have no source and fail with a reason; `sample_compare` with a level, bias or gradient, cube texture reads, device-memory atomics and a few built-ins are not supported (reported per stage).

Normal maps differ between platforms: Android and other mobile builds sample them as RGB, while Direct3D and desktop builds store two channels (DXT5nm or BC5). The OpenGL, Vulkan and Metal converters rewrite the samples of textures that the shader's properties mark `[Normal]` for programs from mobile build targets (Android, Magic Leap, iOS, tvOS and visionOS), so they read correctly in an editor with either mobile encoding (RGB or DXT5nm-style). Desktop Vulkan and macOS Metal programs already read normal maps the way an editor stores them; OpenGL programs from other targets get a helper for the RGB form.

Windows games of Unity 2019 and later usually contain only Direct3D 11 programs, which Direct3D 12 players also use. Android games usually have Vulkan and OpenGL ES 3 programs (Vulkan is preferred), and macOS and iOS games Metal programs.

## The shader recovery report

Every export with the Decompilation (Beta) format writes `AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json` and a short `ShaderRecoveryReport.md`. Exports with another format write neither.

The JSON report has:

- the Unity version, the shader export format (always `Decompile`), `beta: true`, and the Shader Graph settings;
- `totals`: shaders, `decompiled` (shaders written with decompiled programs), `nothingToDecompile` (shaders without passes, written as ShaderLab without sub-shaders), `dummyFallback`, `source`, the shaders by status (`ok`, `partial`, `failed`, `skipped`), passes, variants found, written, partial and failed, Shader Graph candidates (shaders with Shader Graph evidence) and graphs written, and the decompilation time;
- `platforms`: per decompiled graphics API, the number of shaders, decompiled shaders, shaders with nothing to decompile and fallbacks;
- `commonReasons`: the reasons of the shaders that are not complete, each counted once per shader, most frequent first;
- `shaders`: per shader its name, path in the project, decompiled platform, available platforms, status, output, passes, variants, time and reasons, and `passDetails` with each pass's kind, name, status, variants, unsupported stages and reasons with counts;
- `computeShaderTotals` and `computeShaders`: the same for compute shaders, with one `passDetails` entry of kind `Kernel` per kernel. A compute shader that could not be decompiled has the output `AssetFallback`, no path and no written kernel variants. The shader totals do not count compute shaders.

Statuses: `Ok` means every pass with programs was decompiled; `Partial` means output was written but something is missing; `Failed` means nothing could be decompiled; `Skipped` means there was nothing to decompile (a shader without passes, or source text). A shader is never reported as `Ok` when its output is a placeholder. A shader without passes is counted as `nothingToDecompile`, not as `decompiled`, because Unity substitutes its error shader for ShaderLab without sub-shaders. The Markdown report has the same totals, the platforms, the most common reasons and one row per shader with its first reason, a compute shader section with one row per compute shader, and with Shader Graph Reconstruction on, one row per Shader Graph candidate with its evidence, outcome, graph file and most important reason. The export log gets one line with the shader and compute shader counts.

## Results

The numbers come from the Debug build, with one export per configuration, the Decompilation (Beta) format and Shader Graph Reconstruction on, unless noted.

**Content Warning** (Unity 6000.0, Windows, Direct3D 11): the project has 141 shader assets; the game's other shaders are Unity's built-in shaders, which the export references instead of copying. 132 are decompiled completely, and 9 are URP shaders whose passes were stripped from the build, written as ShaderLab without sub-shaders (`nothingToDecompile`). No shader falls back to the dummy shader; 366 passes and 3,119 of 3,119 variants are written. The game's one URP Unlit Shader Graph is rebuilt completely as nodes, and its fullscreen Shader Graph is reported as unsupported. Its 35 Amplify Shader Editor shaders carry Shader Graph's URP Unlit material editor and fallback but not its pass names, so they are not taken for Shader Graphs. Exports took 64 and 67 s with the option and 58 s without it (one machine, game already cached), of which the decompiler itself took about 4 s; the decompiled shaders take 40.2 MB. Without the option, the same 141 shader files are written, all of them dummy shaders, and no report.

**Shader test corpus.** A project with original test shaders (unlit, hand-written URP lit with normal maps, emission, alpha clip and shadows, transparent with stencil and vertex animation, integer and loop heavy math, the URP lit shader compiled with DXC, and two Shader Graphs), built for Windows, Android and macOS:

| Build | Decompiled from | Shaders | Decompiled | Without passes | Dummy fallback | Variants written | Shader Graphs rebuilt |
|---|---|---|---|---|---|---|---|
| Windows | Direct3D 11 (DXBC, one shader DXIL) | 43 | 37 | 6 | 0 | 1,039 of 1,039 | 2 (one complete, one partial: occlusion) |
| Android | Vulkan | 43 | 37 | 6 | 0 | 1,039 of 1,039 | 0 (needs Direct3D 11 programs) |
| macOS | Metal | 43 | 37 | 6 | 0 | 1,039 of 1,039 | 0 (needs Direct3D 11 programs) |

The export logs have no errors.

**Compute shaders and memory instructions** (the test tool's `--compute` mode compiles every written kernel variant for its original profile, `cs_5_0`, with its kernel macro and keywords, and compares it with the original program; up to 4 programs per kernel for the games):

| Build | Compute shaders | Decompiled | Kernel variants compile | Same interface | Same instruction count | Mean opcode similarity |
|---|---|---|---|---|---|---|
| Shader test corpus, Windows | 9 | 8 (1 has only Vulkan kernels) | 73 of 73 | 73 of 73 | 75.3% | 0.989 |
| Second test corpus, Windows | 10 | 8 (1 DXIL, 1 only Vulkan) | 77 of 77 | 77 of 77 | 76.6% | 0.990 |
| Animal Company (Unity 6000, VFX Graph) | 273 | 272 | 573 of 573 | 569 of 573 | 19.7% | 0.966 |
| Lethal Company (Unity 2022.3, HDRP) | 122 | 115 (6 with every kernel stripped, 1 only Vulkan) | 445 of 445 | 444 of 445 | 42.0% | 0.976 |

The test corpus's pattern kernel and the five kernels of the second corpus's compute shader (groupshared reduction, structured buffer atomics, an append buffer, a byte address buffer with an atomic and a barrier, a 3D texture write) recompile to exactly the original instructions and bindings. The remaining interface differences are a load the original compiler kept although its result is unused, and two sampler registers with the same inline state that the output declares once. The declared component counts of typed views were checked against the HDRP source of Lethal Company's compute shaders: where a kernel copies its padding lane, the three-component outputs of deferred lighting, motion blur, planar reflection filtering, volumetric clouds and post-processing (`float3` or `float4` per keyword variant, like the source's `CTYPE`) and the two-component outputs of exposure, shadow map blur and cloud baking are declared as in the source; views that only clears write (`uint` textures, indirect argument buffers) get one component, and the SDF baker's ray map keeps four components in its clear kernel. The instruction differences come from the newer compiler that checks the output (loop exits written as `if (...) break;`, integer multiply-adds split into shifts and additions, and loads it merges), not from the memory instructions. Vertex and fragment programs with views, checked the same way: Animal Company's voxelize shader (structured buffer loads and stores and atomics, before partial with 16 variants failing to compile) compiles 4 of 4 variants with the original interface; its 113 VFX Graph output shaders read particle attributes from byte address buffers with no unsupported instruction; Lethal Company's 66 HDRP shaders (pixel shader atomics in the debug passes, depth-only passes without outputs) compile 546 of 546 variants with the original interface in 1,026 of 1,026 stages.

**Unity compiles the output.** The decompiled shaders and rebuilt graphs of each export were imported into a new Unity 6000.0.79f1 project with the Universal Render Pipeline, and every pass was compiled with Unity's own shader compiler through `ShaderData.Pass.CompileVariant`: for Direct3D 11 with no keywords and with each of up to 12 of the shader's keywords, and for Vulkan, OpenGL ES 3 and Metal (through Unity's cross-compiler) with no keywords.

| Export | Imported without errors | Direct3D 11 | Vulkan | OpenGL ES 3 | Metal |
|---|---|---|---|---|---|
| Content Warning | 142 of 142 (141 shaders, 1 graph) | 7,094 of 7,094 | 852 of 852 | 852 of 852 | 852 of 852 |
| Corpus, Windows | 45 of 45 (43 shaders, 2 graphs) | 2,368 of 2,368 | 296 of 296 | 296 of 296 | 296 of 296 |
| Corpus, Android (from Vulkan) | 43 of 43 | 1,868 of 1,868 | 256 of 256 | 256 of 256 | 256 of 256 |
| Corpus, macOS (from Metal) | 43 of 43 | 1,848 of 1,848 | 256 of 256 | 256 of 256 | 256 of 256 |

The counts leave out the shaders without passes, for which Unity substitutes its error shader. Earlier imports found two ShaderLab problems that the Direct3D compiler check cannot see, both fixed before these numbers: property defaults written with exponents (`1E-05`, and Integer properties, whose default Unity stores as the bits of an int) and sub-shaders without passes.

**Compared with the original programs** (measured with the decompiler's branches before they were merged and before the final review fixes). The decompiler's test tool recompiles every written variant with the Direct3D shader compiler and compares the result with the original programs:

- Direct3D 11: all 195 shaders of Content Warning including Unity's built-in ones; 3,389 of 3,389 variants compile, 84.5% of the recompiled stages have exactly the original interface (signatures, every constant buffer member at its offset, every resource in its register), 97.1% are within 10% of the original instruction count, and the mean opcode similarity is 0.988.
- DXIL: the corpus shader compiled with DXC is the same source as one compiled with FXC. Its decompiled programs, recompiled with FXC, match the FXC programs' interface in 32 of 32 stages; the vertex, shadow and depth stages have identical opcode histograms, and the overall similarity is 0.958.
- Vulkan, OpenGL ES and Metal, compared with the Direct3D 11 build of the same corpus: mean opcode similarity 0.979 (Vulkan), 0.970 (OpenGL ES) and 0.985 (Metal). The remaining differences are mostly real platform differences: mobile quality paths, OpenGL's depth and fog conventions, and uniforms or inputs the mobile compilers removed.
- OpenGL ES on real games: in four Android and Quest games, 10,331 of 10,379 GLSL programs (99.5%) are translated and compile; the rest are video decoding programs that use external OES textures. With the test project's 2021.3 and 2022.3 Android builds, 11,173 of 11,245 (99.4%).

**Rendering.** The corpus test scene was rendered in Unity with the decompiled shaders in place of the originals and compared with reference renders of the original project, on separate branches before they were merged:

- Direct3D 11: the unlit, lit and transparent shaders render identically to the originals.
- Vulkan (after the normal map conversion): 13 of 14 images match within one level, 6 of them pixel for pixel. In the image of the lit shader compiled by Unity's default compiler, 0.5% of the pixels differ, along one edge of the sphere's silhouette; the same shader compiled with DXC matches. Before the conversion, the normal-mapped lit shaders differed visibly.
- OpenGL ES: 20 of 20 images match, 12 pixel for pixel and 8 within one level in at most 644 pixels.
- Metal: 16 of 20 images are pixel-identical and 4 differ by at most one level in a few pixels.
- Shader Graph: with the two rebuilt corpus graphs in place of the originals, both render pixel-identically to the originals (measured before the final review fixes).

Content Warning's decompiled shaders were also compared with the game's store screenshots in matched views, before the merge. Most matched colors (grass, house walls, corridor brightness) agree closely; bushes and the upper sky come out more saturated than in the screenshots. No difference could be traced to a decompiled shader; the likely but unconfirmed cause is bloom and the game's runtime post-processing.

**Release build.** The Native AOT publish has the same three trim and AOT warnings as before (SwaggerThemes and SharpGLTF) and no new ones. The released Windows x64 executable is 145.7 MB, 4.1 MB (2.9%) more than 2.0.0-remastered.1's. Its exports of the three corpus builds write the same shader files as the Debug build.

## Shader Graph Reconstruction (beta)

> **Experimental.** A reconstructed graph is rebuilt from the compiled shader. It is not the original graph: node layout, names, groups, sub-graphs and unused nodes are gone, and parts that cannot be expressed as nodes are kept as code in Custom Function nodes. A sticky note in each graph and the report say so.

With Shader Graph Reconstruction on, shaders made with Shader Graph are detected by the `ShaderGraphShader` tag that Shader Graph 12 and later put on every sub-shader and pass, with its `ShaderGraphTargetId`. Older graphs are detected by the `Shader Graphs/` name prefix, or by Shader Graph's pass names (`Universal Forward`, `Universal 2D`) together with its `Hidden/Shader Graph/FallbackError` fallback or a material editor named after Shader Graph; without a target id, the URP `UniversalMaterialType` tag gives the target. Other shader editors, such as Amplify Shader Editor, copy Shader Graph's fallback and URP material editors but name their passes differently (`Forward`, `DepthOnly`): such a shader is not taken for a Shader Graph, so it is neither rebuilt nor listed. Shader Graph's own helper shaders (`Hidden/Shader Graph/...`) are not listed. The export and the reconstructor use the same detection, so every listed shader gets an outcome and a reason. For Universal Render Pipeline **Lit** and **Unlit** graphs with Direct3D 11 programs, an editable graph is rebuilt:

- **Blackboard:** the material properties with their names, reference names, defaults and flags, and the graph's keywords as boolean keywords.
- **Graph settings:** surface type, blending, alpha clipping, render face, depth write and test, shadows and, for Lit, the workflow and normal space.
- **Blocks:** each output block (base color, normal, metallic, smoothness, emission, alpha, vertex position and the others) is traced back through the decompiled fragment or vertex program. Patterns that map to nodes become nodes: texture samples (including normal maps and texture arrays), tiling and offset, arithmetic, lerp, dot and normalize, time, position and normal, and transforms. Anything else is written as HLSL in a Custom Function node, and constants the compiler folded become constant values.
- **Status:** a graph whose blocks were all rebuilt is `Reconstructed`. A graph is `Partial` when a block's value cannot be recovered and keeps its default (occlusion is the common case, because a constant occlusion is folded into the lighting); when a pass its blocks were read from has instructions the converter does not translate or returns early under a condition, because values read from such a pass can be wrong without looking unknown; when a value the graph cannot hold (NaN or infinity) was written as 0; or, with Allow Material Override, when no variant in the build shows Alpha or Alpha Clip Threshold, which Shader Graph keeps active so that materials can turn clipping and transparency on (for a graph that does not clip by default, only an `_ALPHATEST_ON` variant of the DepthOnly or ShadowCaster pass shows them), so those blocks are not recovered. Unsupported targets or graphics APIs are `Failed`, with the reason, and no graph is written.

What the export writes:

- The graph is written next to the decompiled shader as `<shader file> (Reconstructed).shadergraph`, without a `.meta` file, so Unity assigns it a GUID and the Shader Graph importer when the project opens. Its shader name is the original's with " (Reconstructed)" added, so both import side by side.
- The decompiled `.shader` stays the asset that materials reference, so a missing or wrong graph never breaks a material. To use the graph, assign it to the material.
- The report lists every Shader Graph candidate with its evidence, target, outcome and reasons, the most important first: blocks that were not recovered, blocks rebuilt as code, block values assumed without evidence (such as the mesh's vertex normal when no vertex program outputs one), the reconstruction's notes, the blackboard and target setting caveats, and last the reminder that the graph is not the original.
- A reconstruction or graph write that fails is reported as `Failed` with the reason, a partly written graph file is removed, and the export continues.

Not supported yet: HDRP, Sprite, Decal, Fullscreen, Canvas and Built-in targets; Vulkan, OpenGL and Metal programs (the graph is rebuilt from Direct3D 11 programs only); the specular workflow and clear coat; inline sampler states (samples use the texture's sampler); loops, switches and integer arithmetic (the block becomes code or is not recovered); screen position and other custom interpolators as graph inputs. Only one keyword variant per pass is read, so code that only other keyword states run is not in the graph. Graphs import in Unity 6000.0 (Shader Graph 17) and 2022.3 (Shader Graph 14).

For other reconstructors: the export calls the `IShaderGraphReconstructor` installed in `ShaderGraphReconstructorRegistry.Reconstructor` (`Source/AssetRipper.ShaderDecompiler/Reconstruction`), which gets the shader, the decompilation result and the detected Shader Graph evidence, and returns a status, reasons and the graph text.

## Limitations

- Geometry, hull and domain programs and Metal tessellation, mesh and object functions are not converted. Compute kernels are converted from DXBC only: DXIL kernels (`#pragma use_dxc`, wave operations) and Vulkan, OpenGL and Metal kernels are not, and a compute shader that has nothing else is exported as before.
- Structured buffer elements and thread group memory are written as arrays of dwords, because Unity strips the reflection data that names their members. The component count of typed views comes from their uses, because DXBC declares every typed view with four: a store whose padding lanes are computed rather than copied (`float4(a, b, a, a) * 2`) shows four, a view that is only cleared gets one, and a view that is only read in lane x gets one. Direct3D runs the output the same either way; Unity's cross-compilers may choose the image format of Vulkan, OpenGL ES and Metal views from the declared count. Views of vertex and fragment programs are bound by register (`register(u1)`); Unity records no names for them, so they get placeholder names such as `_Uav1`.
- Each converter has instructions it does not translate yet (listed under [Platforms](#platforms)); they are marked `// ERROR:` in the HLSL or fail the variant, and the report always says so.
- Normal maps: samples are converted only for textures that the shader's properties mark `[Normal]`. A mobile shader that samples a normal map through a texture without that flag reads it in the wrong encoding in an editor. The Metal conversion for iOS has unit tests only (there is no iOS build in the corpus).
- OpenGL programs keep OpenGL's conventions (reversed depth off, texture origin at the bottom, mobile quality paths), and mobile programs (OpenGL ES, Metal) keep only the uniforms and inputs they use, so their constant buffer layouts can differ from the Direct3D original. Unity binds by name, so this does not stop them from working.
- The HLSL is low level: registers become variables (`tmp0`, `itmp0`, or the platform compiler's names such as `u_xlat0`), inputs and outputs are copied through register variables, matrix multiplications are unrolled and loops with conditional exits use `if (...) { break; }`. It compiles and matches the original closely, but it is not the shader's original source.
- The decompiled shaders are self-contained: they do not include Unity's shader libraries (`UnityCG.cginc`, the URP or HDRP ShaderLibrary), so they work without those packages but do not pick up later changes to them. The SRP Batcher needs `UnityPerMaterial` to be identical in every pass, which is not guaranteed yet.
- Vertex and fragment programs of one variant that bind a constant buffer to different registers, or declare it with different sizes, cannot both be matched by one declaration; the recompiled program then differs in its bindings. Unity reflects bindings after compiling, so this is cosmetic.
- Only the keyword variants in the build are decompiled. The `multi_compile` lines let Unity compile other combinations of the same keywords, which then use the default variant (the one without keywords, or else the one with the fewest).
- Projects for Unity versions before 5.6 always get the dummy shader, because `HLSLPROGRAM` blocks need Unity 5.6.
- Decompiled shaders are larger than the originals' source: about 40 MB for Content Warning's 141 shaders.
- The dummy fallback is AssetRipper's dummy shader exporter, unchanged. It writes property defaults the way the decompiler did before the fix above, so a fallback shader with an Integer property, or a default small or large enough to be written with an exponent, does not parse in Unity.
- Validation coverage is uneven: Vulkan was also checked on Android builds of Unity 2021.3, 2022.3, 6000.0 and 6000.3 (every variant compiles), but OpenGL Core and OpenGL ES 2 are covered only by unit tests, DXIL by one corpus shader and synthetic tests, and Metal by one macOS build of Unity 6000.0 (no iOS build).
- Shader Graph Reconstruction: see [its section](#shader-graph-reconstruction-beta).

## Implementation

- `Source/AssetRipper.ShaderDecompiler`: the decompiler. `ShaderDecompilation.Decompile(shader)` returns the ShaderLab text and a report per pass, variant and stage. Failures are contained per stage, variant and pass. Folders: `Blobs` and `Programs` (Unity's shader data and variant collection), `DirectX` (DXBC), `Dxil`, `Vulkan` (SPIR-V and SMOL-V), `Gles` (GLSL), `Metal` (MSL), `Usil` (the intermediate form and its passes), `Hlsl` and `ShaderLab` (the writers), `ShaderGraph` (the reconstructor), `Reconstruction` (the export's Shader Graph hook and detection), `Validation` (the checks the test tool uses).
- `Source/AssetRipper.Export.UnityProjects/Shaders/Decompilation`: `DecompiledShaderExporter` (decompiles each shader, writes the text or the dummy fallback, calls the Shader Graph reconstructor), `DecompiledComputeShaderExporter` and `ComputeShaderExportCollection` (decompile each compute shader when its collection is created, write the `.compute` file and its `ComputeShaderImporter` meta, or leave the compute shader to the next exporter), `ShaderRecoveryExport` (adds the exporters when the settings ask for it and keeps the report of the game's last export), `ShaderRecoveryReportPostExporter` and `ShaderRecoveryReportWriter` (the report).
- `Source/AssetRipper.ShaderDecompiler/Compute` and `ComputeShaderDecompilation`: compute shaders. `ComputeShaderReader` reads the kernels and keyword variants of one renderer and builds their binding metadata, `ComputeShaderWriter` writes the `.compute` source, and `IComputeKernelBackend` converts kernel programs (`DirectXComputeKernelBackend` for DXBC).
- Upstream files: `ExportHandler.cs` gets a using, one line that attaches the exporter and one line for the report post-exporter; `ExportSettings.cs` gets `EnableShaderGraphReconstruction` and its log line; `ShaderExportModeDropDownSetting.cs` labels the Decompile option "Decompilation (Beta)" with its description in the free edition, instead of "not available"; `SettingsPage.cs` gets two calls that open and close the tabs and loses upstream's disabled Static Mesh Separation checkbox (the fork's own checkbox and the Additional Features tab are in `SettingsPage.AdditionalFeatures.cs`); `Localizations/en_US.json` gets the new texts. `ProjectExporter.Overrides.cs` is unchanged: `ShaderRecoveryExport` replaces the shader exporter only when the format is Decompile, so Dummy Shader and Yaml Asset work as before.
- The decompiler writes no files and starts no processes. The Direct3D compiler wrapper in the decompiler project is used only by the test tool and the tests, not by the export.
- Tests: `Source/AssetRipper.Export.Tests/ShaderRecovery` (the exporter with its fallbacks, the report, the Shader Graph hook, whole exports through `ExportHandler`), `Source/AssetRipper.Export.Tests/ShaderDecompiler` (the decompiler, with round trips through the Direct3D compiler on Windows), `Source/AssetRipper.GUI.Web.Tests` (the settings page tabs, a save that posts what a browser posts, saved settings, the MCP settings and `shader_report`).
- Test tool: `Source/AssetRipper.Tools.ShaderDecompilerTester` loads a game, decompiles every shader, compiles every written variant with the Direct3D shader compiler, compares the result with the original programs and checks Unity's sampler naming rules. With `--compute` it does the same for every compute shader and kernel variant.

## Credits

The decompiler builds on earlier open source work:

- [USCSandbox](https://github.com/nesrak1/USCSandbox) by **nesrak1**: the USIL intermediate language, the DXBC to USIL conversion, the USIL passes and the first HLSL writer.
- [UnityShaderDecompiler](https://github.com/qfprom/UnityShaderDecompiler) by **qfprom**, the USCSandbox fork this work started from, with Vulkan and Metal support and fixes by **Juelz Irons**.
- [uTinyRipper](https://github.com/mafaca/UtinyRipper) by mafaca: the original Unity shader blob and parsed-form handling that AssetRipper inherited.
- [3Dmigoto](https://github.com/bo3b/3Dmigoto): the DXBC token decoding follows its shader disassembler.
- [SMOL-V](https://github.com/aras-p/smol-v) by Aras Pranckevičius: the SPIR-V compression Unity uses for Vulkan programs.

Their licenses are in `Source/Licenses`.
