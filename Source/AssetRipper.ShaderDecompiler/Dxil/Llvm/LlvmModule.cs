namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// An LLVM module read from bitcode: its globals, functions and named metadata.
/// </summary>
internal sealed class LlvmModule
{
	/// <summary>
	/// The bitcode format version: 1 means operands are numbered relative to the instruction.
	/// </summary>
	public int Version { get; set; }

	/// <summary>
	/// The target triple, such as dxil-ms-dx.
	/// </summary>
	public string Triple { get; set; } = string.Empty;

	/// <summary>
	/// The global variables.
	/// </summary>
	public List<LlvmGlobalVariable> Globals { get; } = [];

	/// <summary>
	/// The functions, declarations and definitions.
	/// </summary>
	public List<LlvmFunction> Functions { get; } = [];

	/// <summary>
	/// The named metadata, such as dx.entryPoints, by name.
	/// </summary>
	public Dictionary<string, List<LlvmMetadata?>> NamedMetadata { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The operands of the named metadata <paramref name="name"/>, or an empty list.
	/// </summary>
	public IReadOnlyList<LlvmMetadata?> GetNamedMetadata(string name)
	{
		return NamedMetadata.TryGetValue(name, out List<LlvmMetadata?>? operands) ? operands : [];
	}
}
