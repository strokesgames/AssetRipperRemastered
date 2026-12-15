namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A binding of a named buffer to a register, used for constant buffer bindings and structured buffers.
/// </summary>
/// <param name="Name">The buffer name.</param>
/// <param name="Index">The register index.</param>
/// <param name="ArraySize">The array size, 0 when not an array.</param>
internal sealed record class BufferBinding(string Name, int Index, int ArraySize);
