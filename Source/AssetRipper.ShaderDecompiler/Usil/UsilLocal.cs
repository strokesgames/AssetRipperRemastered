namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A local variable of a converted function, such as a temporary register or the immediate constant buffer.
/// </summary>
internal sealed class UsilLocal
{
	/// <summary>
	/// Creates a local.
	/// </summary>
	public UsilLocal(string type, string name, UsilLocalType usilType, bool isArray = false)
	{
		Type = type;
		Name = name;
		UsilType = usilType;
		IsArray = isArray;
	}

	/// <summary>
	/// The HLSL type.
	/// </summary>
	public string Type { get; }

	/// <summary>
	/// The variable name.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// The USIL shape of the variable.
	/// </summary>
	public UsilLocalType UsilType { get; }

	/// <summary>
	/// Whether the variable is an array.
	/// </summary>
	public bool IsArray { get; }

	/// <summary>
	/// The array length of an array without initial values.
	/// </summary>
	public int ArrayLength { get; set; }

	/// <summary>
	/// The initial values of an array local.
	/// </summary>
	public List<UsilOperand> DefaultValues { get; } = [];
}
