namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// A preprocessor macro.
/// </summary>
/// <param name="Name">The macro name.</param>
/// <param name="Parameters">The parameter names of a function-like macro, or null for an object-like macro.</param>
/// <param name="Body">The replacement as preprocessing tokens, whitespace included.</param>
internal sealed record class GlslMacro(string Name, IReadOnlyList<string>? Parameters, IReadOnlyList<string> Body);
