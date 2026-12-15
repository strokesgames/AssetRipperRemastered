namespace AssetRipper.ShaderDecompiler.Dxil.Llvm;

/// <summary>
/// A metadata item: a string, a constant value or a node of other items.
/// </summary>
internal abstract class LlvmMetadata
{
}

/// <summary>
/// A metadata string.
/// </summary>
internal sealed class LlvmMetadataString : LlvmMetadata
{
	/// <summary>
	/// Creates the string.
	/// </summary>
	public LlvmMetadataString(string value)
	{
		Value = value;
	}

	/// <summary>
	/// The text.
	/// </summary>
	public string Value { get; }

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"!\"{Value}\"";
	}
}

/// <summary>
/// A constant or global used as metadata.
/// </summary>
internal sealed class LlvmMetadataValue : LlvmMetadata
{
	/// <summary>
	/// Creates the item for the value with id <paramref name="valueId"/>.
	/// </summary>
	public LlvmMetadataValue(int valueId)
	{
		ValueId = valueId;
	}

	/// <summary>
	/// The module value id.
	/// </summary>
	internal int ValueId { get; }

	/// <summary>
	/// The value, once resolved.
	/// </summary>
	public LlvmValue? Value { get; set; }

	/// <inheritdoc/>
	public override string ToString()
	{
		return Value?.ToString() ?? "?";
	}
}

/// <summary>
/// A metadata node: a tuple of metadata items, some of which may be null.
/// </summary>
internal sealed class LlvmMetadataNode : LlvmMetadata
{
	/// <summary>
	/// Creates a node with the given operand ids (metadata id plus one, zero for null).
	/// </summary>
	public LlvmMetadataNode(int[] operandIds)
	{
		OperandIds = operandIds;
		Operands = new LlvmMetadata?[operandIds.Length];
	}

	/// <summary>
	/// The operand ids before they are resolved: metadata id plus one, or zero for null.
	/// </summary>
	internal int[] OperandIds { get; }

	/// <summary>
	/// The operands.
	/// </summary>
	public LlvmMetadata?[] Operands { get; }

	/// <summary>
	/// The operand at <paramref name="index"/>, or null when it is missing.
	/// </summary>
	public LlvmMetadata? Get(int index)
	{
		return index >= 0 && index < Operands.Length ? Operands[index] : null;
	}

	/// <summary>
	/// The integer constant at <paramref name="index"/>, or <paramref name="fallback"/>.
	/// </summary>
	public long GetInteger(int index, long fallback = 0)
	{
		// Zero is often written as a null constant rather than an integer record.
		return Get(index) is LlvmMetadataValue { Value: LlvmConstant { Kind: LlvmConstantKind.Integer or LlvmConstantKind.Null } constant }
			? constant.IntegerValue
			: fallback;
	}

	/// <summary>
	/// The string at <paramref name="index"/>, or empty.
	/// </summary>
	public string GetString(int index)
	{
		return Get(index) is LlvmMetadataString text ? text.Value : string.Empty;
	}

	/// <summary>
	/// The node at <paramref name="index"/>, or null.
	/// </summary>
	public LlvmMetadataNode? GetNode(int index)
	{
		return Get(index) as LlvmMetadataNode;
	}
}

/// <summary>
/// A metadata record the decompiler does not use, such as debug information. It keeps its place in the numbering.
/// </summary>
internal sealed class LlvmMetadataOther : LlvmMetadata
{
	/// <summary>
	/// The shared instance.
	/// </summary>
	public static LlvmMetadataOther Instance { get; } = new();
}
