namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// The outcome of one <see cref="D3DShaderCompiler.Compile"/> call.
/// </summary>
/// <param name="Success">Whether the source compiled.</param>
/// <param name="Messages">The compiler's errors and warnings.</param>
/// <param name="Bytecode">The DXBC container, or empty when compilation failed.</param>
public sealed record class D3DCompileResult(bool Success, string Messages, byte[] Bytecode);
