# Shader Decompilation (beta)

> **Beta.** Shader Decompilation and Shader Graph Reconstruction are beta features. They are off by default, and with both off every export is exactly the same as before. Decompiled shaders compile, but they are rebuilt from compiled programs and can still render differently from the original. Report problems with the shader recovery report attached.

Unity games ship their shaders compiled: ShaderLab state (passes, tags, blending, stencil, properties) plus one compiled program per graphics API and keyword variant. AssetRipper exports them as dummy shaders by default: the properties and fallback are kept, but the shader code is a generic opaque surface shader, so every material looks the same. AssetRipper once had a shader decompiler and removed it in October 2025, closing the bug reports that went with it.

Shader Decompilation (Beta) brings decompilation back as an option. With it on, each shader is exported as ShaderLab with HLSL rebuilt from the shader's compiled programs, so materials keep their real shading. Any shader that cannot be decompiled is exported as the same dummy shader as before, so turning the option on never makes a shader worse.

## Using it

**Settings page.** The settings are on the new **Additional Features** tab of the Settings page, together with the other features AssetRipperRemastered adds. Both tabs belong to one form, so **Save** keeps the settings of both.

| Setting | Default | Effect |
|---|---|---|
| Shader Decompilation (Beta) (`EnableShaderDecompilation`) | off | Shaders are exported as decompiled ShaderLab with HLSL instead of dummy shaders, with a dummy shader fallback per shader. Applies when the Shader Export Format is Dummy Shader (or Decompilation, which the free edition exports as dummies); the Yaml Asset format is never replaced. |
| Shader Graph Reconstruction (Beta) (`EnableShaderGraphReconstruction`) | off | For shaders made with Shader Graph, also writes a `.shadergraph` file next to the decompiled shader, when a reconstructor is available (see [Shader Graph Reconstruction](#shader-graph-reconstruction-beta)). Needs Shader Decompilation; without it, the setting is ignored with a log warning. |

Both settings apply when the export runs, so a loaded game does not have to be loaded again after changing them.

**Headless and saved settings.** The settings are stored in `AssetRipper.Settings.json` like every other setting (`"Export": { "EnableShaderDecompilation": true }`). Settings files written before these options existed load with both off.

**MCP.** `settings_update` and the `settings` argument of `export_start` accept both names. `shader_report` reads the report of the last MCP export or of a folder, and `export_report` has a `shaders` section with its totals (see [McpServer.md](McpServer.md)).

## What the export writes

For every shader asset:

| Case | Written to the `.shader` file | Report `output` |
|---|---|---|
| The shader was decompiled, completely or partly | ShaderLab with one `HLSLPROGRAM` per pass | `Decompiled` |
| Nothing could be decompiled: no supported graphics API, every program unsupported, a decompiler error, or a project for Unity before 5.6 | The dummy shader, exactly as without the option | `DummyFallback` |
| The shader asset holds its own source text (some old or editor-built shaders) | That text, as AssetRipper already does | `Source` |

A shader is decompiled from one graphics API: Direct3D 11 when the game has it, otherwise the first of Vulkan, OpenGL ES 3, OpenGL Core and Metal that it has. A shader that is only partly decompiled (for example one pass uses a geometry program, or a few variants fail) is still exported decompiled, because the rest of it is real; the report lists what is missing.

The decompiled ShaderLab keeps the properties with their attributes and defaults, the sub-shader and pass tags, LOD, every render state (blending per render target, depth, culling, stencil with property references, color mask, offset, conservative rasterization), `UsePass`, `GrabPass`, `Fallback`, `CustomEditor`, `CustomEditorForRenderPipeline` and `Dependency`. Each pass has one `HLSLPROGRAM` with:

- `#pragma vertex`, `#pragma fragment` and the shader model of the original programs;
- `multi_compile` and `shader_feature_local` lines rebuilt from the keyword variants the build contains (`multi_compile_instancing` when an instanced variant exists), so Unity compiles the same variants;
- the constant buffers, textures, samplers and buffers of all variants, shared where they are identical, with members at the offsets Unity's metadata records;
- one branch per distinct program pair, selected by the keywords of its variant.

Unsupported instructions are never silently dropped: an instruction the decompiler cannot translate becomes a `// ERROR:` comment at its place in the HLSL, and the stage is reported as partial.

## Platforms

| Graphics API | Programs | Status in this beta |
|---|---|---|
| Direct3D 11 / 12 | DXBC (Shader Model 4.0 and 5.0) | Decompiled: vertex and fragment programs |
| Direct3D 11 / 12 | DXIL (Shader Model 6, `#pragma use_dxc`) | Not decompiled; the affected variants are stubs, and a shader with nothing else falls back to the dummy shader |
| Vulkan | SPIR-V (SMOL-V compressed) | Not decompiled yet; dummy fallback |
| OpenGL ES 3, OpenGL Core | GLSL | Not decompiled yet; dummy fallback |
| Metal | MSL | Not decompiled yet; dummy fallback |
| Direct3D 9, OpenGL ES 2, Direct3D 11 feature level 9 | | Not decompiled; dummy fallback |

Within Direct3D 11 programs, geometry, hull and domain programs are not converted: the pass keeps its vertex and fragment programs and is reported as partial. Compute shaders are a different asset type and are exported as before.

Windows games of Unity 2019 and later usually contain only Direct3D 11 programs, which Direct3D 12 players also use. Android games usually have Vulkan and OpenGL ES 3 programs, and macOS and iOS games Metal programs; their shaders are listed in the report with the dummy fallback until those converters are added.

## The shader recovery report

Every export with Shader Decompilation on writes `AuxiliaryFiles/ShaderRecovery/ShaderRecoveryReport.json` and a short `ShaderRecoveryReport.md`. Exports with the option off write neither.

The JSON report has:

- the Unity version, the shader export format that was replaced, `beta: true`, and the Shader Graph settings;
- `totals`: shaders, `decompiled`, `dummyFallback`, `source`, the shaders by status (`ok`, `partial`, `failed`, `skipped`), passes, variants found, written, partial and failed, Shader Graph candidates and graphs written, and the decompilation time;
- `platforms`: per decompiled graphics API, the number of shaders, decompiled shaders and fallbacks;
- `commonReasons`: the reasons of the shaders that are not complete, each counted once per shader, most frequent first;
- `shaders`: per shader its name, path in the project, decompiled platform, available platforms, status, output, passes, variants, time and reasons, and `passDetails` with each pass's kind, name, status, variants, unsupported stages and reasons with counts.

Statuses: `Ok` means every pass with programs was decompiled; `Partial` means output was written but something is missing; `Failed` means nothing could be decompiled; `Skipped` means there was nothing to decompile (a shader without passes, or source text). A shader is never reported as `Ok` when its output is a placeholder. The Markdown report has the same totals, the platforms, the most common reasons and one row per shader with its first reason.

## Results

The numbers come from the Debug build, with one export per configuration, unless noted.

**Content Warning** (Unity 6000.0, Windows, Direct3D 11): the project has 141 shader assets; the game's other shaders are Unity's built-in shaders, which the export references instead of copying. 132 are decompiled completely, and 9 are URP shaders whose passes were stripped from the build, written as ShaderLab without sub-shaders. No shader falls back to the dummy shader; 366 passes and 3,119 of 3,119 variants are written. The export took 76 to 85 s with the option and 59 s without it, of which the decompiler itself took 3.6 to 5.4 s; the decompiled shaders take 37 MB. Without the option, the same 141 shader files are written, all of them dummy shaders, and no report.

**Shader test corpus.** A project with original test shaders (unlit, hand-written URP lit with normal maps, emission, alpha clip and shadows, transparent with stencil and vertex animation, integer and loop heavy math, the URP lit shader compiled with DXC, and two Shader Graphs), built for Windows, Android and macOS:

| Build | Shaders | Decompiled | Without passes | Dummy fallback | Notes |
|---|---|---|---|---|---|
| Windows (Direct3D 11) | 43 | 36 | 6 | 1 | The fallback is the shader compiled with `#pragma use_dxc`, whose programs are DXIL |
| Android (Vulkan, OpenGL ES 3) | 43 | 0 | 6 | 37 | Vulkan is not decompiled yet |
| macOS (Metal) | 43 | 0 | 6 | 37 | Metal is not decompiled yet |

The export logs have no errors.

**Unity compiles the output.** The decompiled shaders of both Windows exports were imported into a new Unity 6000.0.79f1 project, and every pass was compiled with Unity's own shader compiler through `ShaderData.Pass.CompileVariant`: for Direct3D 11 with no keywords and with each of up to 12 of the shader's keywords, and for Vulkan, OpenGL ES 3 and Metal (through Unity's cross-compiler) with no keywords.

| Export | Shaders imported without errors | Direct3D 11 compiles | Vulkan | OpenGL ES 3 | Metal |
|---|---|---|---|---|---|
| Content Warning | 141 of 141 | 6,884 of 6,884 | 838 of 838 | 838 of 838 | 838 of 838 |
| Shader corpus (Windows) | 43 of 43 | 1,778 of 1,778 | 256 of 256 | 256 of 256 | 256 of 256 |

The counts leave out the shaders without passes, for which Unity substitutes its error shader. The first import found two ShaderLab problems that the Direct3D compiler check cannot see, both fixed before these numbers: property defaults written with exponents (`1E-05`, and Integer properties, whose default Unity stores as the bits of an int) and sub-shaders without passes.

The decompiler's own test tool compares the programs too: it decompiles all 195 shaders of Content Warning including Unity's built-in ones, compiles every written variant with the Direct3D shader compiler and compares the result with the original programs. 3,389 of 3,389 variants compile (vertex and fragment), 84.5% of the recompiled stages have exactly the original interface (input and output signatures, every constant buffer member at its offset, every resource in its register), 97.1% are within 10% of the original instruction count, and the mean opcode similarity is 0.988. The remaining interface differences are mostly constant buffers bound to different registers in the vertex and fragment programs, which does not matter to Unity because it reflects bindings after compiling.

Compiling is not the same as rendering the same: the decompiled shaders have not yet been compared with the originals on screen.

**Release build.** The Native AOT publish has the same three trim and AOT warnings as before (SwaggerThemes and SharpGLTF) and no new ones. The Windows x64 executable is 143.1 MB, 1.7 MB more than the build of 2026-12-13 without the decompiler. Its exports of Content Warning and the Windows corpus write the same shader files, byte for byte, as the Debug build.

## Shader Graph Reconstruction (beta)

Shader Graph Reconstruction is wired into the export, but this build has no reconstructor, so it does not write graphs yet. With it on, shaders that look like Shader Graph output are listed in the report as `Unavailable`, with the evidence: the `ShaderGraphShader` tag that Shader Graph 12 and later put on every sub-shader and pass (with its `ShaderGraphTargetId`, such as `UniversalLitSubTarget`), or a material editor whose name contains "ShaderGraph" for older versions. The decompiled shader is exported either way.

How a reconstructor plugs in:

- It implements `IShaderGraphReconstructor` (`Source/AssetRipper.ShaderDecompiler/Reconstruction`): `Reconstruct(shader, decompilation, origin)` gets the shader asset, the full decompilation result (including failed ones) and the detected Shader Graph evidence or null, and returns a `ShaderGraphReconstructionResult` with a status, reasons and the `.shadergraph` text.
- It is installed once with `ShaderGraphReconstructorRegistry.Reconstructor`. The export reads it when it starts and names it in the report.
- It returns `Skipped` for shaders it does not handle; those are left out of the report unless they carried Shader Graph evidence.

What the export does with the result:

- A graph with status `Ok` or `Partial` and text is written next to the decompiled shader as `<shader file name>.shadergraph`, without a `.meta` file, so Unity assigns it a GUID and the Shader Graph importer when the project opens. The report records the path and the outcome (`Reconstructed` or `Partial`).
- The decompiled `.shader` stays the asset that materials reference, so a missing or wrong graph never breaks a material. Making the graph the referenced asset would mean changing every material's shader reference to the graph's sub-asset, which is left for when reconstruction is reliable.
- The graph defines its own shader name; a reconstructor should give it one that differs from the original shader's, so both can be imported side by side.
- A reconstructor that throws or returns an empty graph is reported as `Failed` with the reason, and the export continues.

## Limitations

- Only Direct3D 11 DXBC programs are decompiled. Vulkan, OpenGL ES, OpenGL Core, Metal and DXIL programs give dummy fallbacks for now.
- Geometry, hull and domain programs are not converted, and raw or structured UAV stores, atomics, double precision and shader interfaces are reported as unsupported instructions.
- The HLSL is low level: registers become variables (`tmp0`, `itmp0`), inputs and outputs are copied through register variables, matrix multiplications are unrolled and loops with conditional exits use `if (...) { break; }`. It compiles and matches the original closely, but it is not the shader's original source.
- The decompiled shaders are self-contained: they do not include Unity's shader libraries (`UnityCG.cginc`, the URP or HDRP ShaderLibrary), so they work without those packages but do not pick up later changes to them. The SRP Batcher needs `UnityPerMaterial` to be identical in every pass, which is not guaranteed yet.
- Vertex and fragment programs of one variant that bind a constant buffer to different registers, or declare it with different sizes, cannot both be matched by one declaration; the recompiled program then differs in its bindings. Unity reflects bindings after compiling, so this is cosmetic.
- Only the keyword variants in the build are decompiled. The `multi_compile` lines let Unity compile other combinations of the same keywords, which then use the default variant (the one without keywords, or else the one with the fewest).
- Projects for Unity versions before 5.6 always get the dummy shader, because `HLSLPROGRAM` blocks need Unity 5.6.
- Decompiled shaders are larger than the originals' source: about 37 MB for Content Warning's 141 shaders.
- The dummy fallback is AssetRipper's dummy shader exporter, unchanged. It writes property defaults the way the decompiler did before the fix above, so a fallback shader with an Integer property, or a default small or large enough to be written with an exponent, does not parse in Unity.
- Decompiled shaders have been compiled in Unity but not yet compared with the originals on screen.
- Shader Graph Reconstruction has no reconstructor in this build.

## Implementation

- `Source/AssetRipper.ShaderDecompiler`: the decompiler. `ShaderDecompilation.Decompile(shader)` returns the ShaderLab text and a report per pass, variant and stage. Failures are contained per stage, variant and pass. The `Reconstruction` folder has the Shader Graph hook and `ShaderGraphOrigin`, the Shader Graph detection.
- `Source/AssetRipper.Export.UnityProjects/Shaders/Decompilation`: `DecompiledShaderExporter` (decompiles each shader, writes the text or the dummy fallback, calls the Shader Graph reconstructor), `ShaderRecoveryExport` (adds the exporter when the settings ask for it and keeps the report of the game's last export), `ShaderRecoveryReportPostExporter` and `ShaderRecoveryReportWriter` (the report).
- Upstream files: `ExportHandler.cs` gets one line that attaches the exporter and one line for the report post-exporter; `ExportSettings.cs` gets the two settings; `SettingsPage.cs` gets two calls that open and close the tabs (the tabs and the Additional Features tab are in `SettingsPage.AdditionalFeatures.cs`). `ProjectExporter.Overrides.cs` is unchanged, so the Shader Export Format options work as before.
- The decompiler writes no files and starts no processes. The Direct3D compiler wrapper in the decompiler project is used only by the test tool and the tests, not by the export.
- Tests: `Source/AssetRipper.Tests/ShaderRecovery` (the exporter with its fallbacks, the report, the Shader Graph hook, whole exports through `ExportHandler`), `Source/AssetRipper.Tests/ShaderDecompiler` (the decompiler, with round trips through the Direct3D compiler on Windows), `Source/AssetRipper.GUI.Web.Tests` (the settings page tabs, a save that posts what a browser posts, saved settings, the MCP settings and `shader_report`).
- Test tool: `Source/AssetRipper.Tools.ShaderDecompilerTester` loads a game, decompiles every shader, compiles every written variant with the Direct3D shader compiler, compares the result with the original programs and checks Unity's sampler naming rules.

## Credits

The decompiler builds on earlier open source work:

- [USCSandbox](https://github.com/nesrak1/USCSandbox) by **nesrak1**: the USIL intermediate language, the DXBC to USIL conversion, the USIL passes and the first HLSL writer.
- [UnityShaderDecompiler](https://github.com/qfprom/UnityShaderDecompiler) by **qfprom**, the USCSandbox fork this work started from, with Vulkan and Metal support and fixes by **Juelz Irons**.
- [uTinyRipper](https://github.com/mafaca/UtinyRipper) by mafaca: the original Unity shader blob and parsed-form handling that AssetRipper inherited.
- [3Dmigoto](https://github.com/bo3b/3Dmigoto): the DXBC token decoding follows its shader disassembler.
- [SMOL-V](https://github.com/aras-p/smol-v) by Aras Pranckevičius: the SPIR-V compression Unity uses for Vulkan programs.

Their licenses are in `Source/Licenses`.
