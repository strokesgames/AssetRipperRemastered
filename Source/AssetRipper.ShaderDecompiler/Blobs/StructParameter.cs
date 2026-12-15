namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A struct member of a constant buffer, as used by instanced constant buffers.
/// </summary>
internal sealed class StructParameter
{
	/// <summary>
	/// Creates a struct parameter.
	/// </summary>
	public StructParameter(string name, int index, int arraySize, int size, IReadOnlyList<ConstantBufferParameter> parameters)
	{
		Name = name;
		Index = index;
		ArraySize = arraySize;
		Size = size;
		Parameters = parameters;
	}

	/// <summary>
	/// The struct variable name.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The byte offset of the struct inside its constant buffer.
	/// </summary>
	public int Index { get; }

	/// <summary>
	/// The array length, or 0 when the struct is not an array.
	/// </summary>
	public int ArraySize { get; }

	/// <summary>
	/// The size of one element in bytes.
	/// </summary>
	public int Size { get; }

	/// <summary>
	/// The members. Their names are prefixed with <see cref="Name"/> and a dot.
	/// </summary>
	public IReadOnlyList<ConstantBufferParameter> Parameters { get; }
}
