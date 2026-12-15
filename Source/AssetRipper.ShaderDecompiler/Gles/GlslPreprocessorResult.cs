namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The output of <see cref="GlslPreprocessor"/>.
/// </summary>
/// <param name="Text">The active source lines with directives removed and macros expanded.</param>
/// <param name="Version">The number from the active #version directive, or 100 when there is none.</param>
/// <param name="IsEs">Whether the version is a GLSL ES version.</param>
/// <param name="Extensions">The extensions named by active #extension directives.</param>
internal sealed record class GlslPreprocessorResult(string Text, int Version, bool IsEs, IReadOnlyList<string> Extensions);
