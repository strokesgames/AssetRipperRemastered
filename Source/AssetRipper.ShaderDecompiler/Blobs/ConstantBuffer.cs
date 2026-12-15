namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A constant buffer used by a sub-program, with its numeric and struct members.
/// </summary>
internal sealed class ConstantBuffer
{
	/// <summary>
	/// Creates a constant buffer.
	/// </summary>
	public ConstantBuffer(string name, int size, bool isPartial, List<ConstantBufferParameter> parameters, List<StructParameter> structs)
	{
		Name = name;
		Size = size;
		IsPartial = isPartial;
		Parameters = parameters;
		Structs = structs;
	}

	/// <summary>
	/// The buffer name, such as <c>$Globals</c> or <c>UnityPerMaterial</c>.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The used size in bytes.
	/// </summary>
	public int Size { get; }

	/// <summary>
	/// Whether this is a partial buffer from the program's common parameters that must be merged into the sub-program's buffer of the same name.
	/// </summary>
	public bool IsPartial { get; }

	/// <summary>
	/// The numeric members.
	/// </summary>
	public List<ConstantBufferParameter> Parameters { get; }

	/// <summary>
	/// The struct members.
	/// </summary>
	public List<StructParameter> Structs { get; }

	/// <summary>
	/// Creates a copy whose member lists can be changed without affecting this buffer.
	/// </summary>
	public ConstantBuffer Clone()
	{
		return new(Name, Size, IsPartial, [.. Parameters], [.. Structs]);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name;
	}
}
