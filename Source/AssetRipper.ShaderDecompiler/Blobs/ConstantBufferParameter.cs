using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Blobs;

/// <summary>
/// A numeric member of a constant buffer: a scalar, vector or matrix, optionally an array.
/// </summary>
internal sealed class ConstantBufferParameter
{
	/// <summary>
	/// Creates a parameter.
	/// </summary>
	public ConstantBufferParameter(string name, ShaderParamType type, int rows, int columns, bool isMatrix, int arraySize, int index)
	{
		Name = name;
		Type = type;
		Rows = rows;
		Columns = columns;
		IsMatrix = isMatrix;
		ArraySize = arraySize;
		Index = index;
	}

	/// <summary>
	/// The parameter name. Struct members are prefixed with the struct name and a dot.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The component type.
	/// </summary>
	public ShaderParamType Type { get; }

	/// <summary>
	/// The number of rows. For vectors this is the component count when <see cref="Columns"/> is 1.
	/// </summary>
	public int Rows { get; }

	/// <summary>
	/// The number of columns.
	/// </summary>
	public int Columns { get; }

	/// <summary>
	/// Whether the parameter is a matrix.
	/// </summary>
	public bool IsMatrix { get; }

	/// <summary>
	/// The array length, or 0 when the parameter is not an array.
	/// </summary>
	public int ArraySize { get; }

	/// <summary>
	/// The byte offset of the parameter inside its constant buffer.
	/// </summary>
	public int Index { get; }

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"{Name} @{Index}";
	}
}
