using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// Where the converter keeps an SSA value: in a register component, as an operand read in place, or as one of the
/// aggregate, handle and pointer forms that only exist between DXIL operations.
/// </summary>
internal abstract class DxilValueSlot
{
}

/// <summary>
/// A scalar value read through an operand: a temporary register component, or an input, constant buffer or immediate
/// read where it is used.
/// </summary>
/// <param name="operand">The operand; every use gets a copy.</param>
internal sealed class DxilOperandSlot(UsilOperand operand) : DxilValueSlot
{
	/// <summary>
	/// The operand; every use gets a copy.
	/// </summary>
	public UsilOperand Operand { get; } = operand;
}

/// <summary>
/// A struct result held in the components of one temporary register, such as a sampled texel: member i is component i.
/// </summary>
/// <param name="register">The temporary register.</param>
internal sealed class DxilVectorSlot(int register) : DxilValueSlot
{
	/// <summary>
	/// The temporary register.
	/// </summary>
	public int Register { get; } = register;
}

/// <summary>
/// A vector value kept as one operand per element, built by insertelement and shufflevector.
/// </summary>
/// <param name="lanes">The elements; every use gets a copy.</param>
internal sealed class DxilLanesSlot(UsilOperand[] lanes) : DxilValueSlot
{
	/// <summary>
	/// The elements; every use gets a copy.
	/// </summary>
	public IReadOnlyList<UsilOperand> Lanes { get; } = lanes;
}

/// <summary>
/// A 16-byte row of a constant buffer, from cbufferLoadLegacy; its members are read in place.
/// </summary>
/// <param name="row">The constant buffer operand without a component selection.</param>
internal sealed class DxilConstantBufferRowSlot(UsilOperand row) : DxilValueSlot
{
	/// <summary>
	/// The constant buffer operand without a component selection.
	/// </summary>
	public UsilOperand Row { get; } = row;
}

/// <summary>
/// A resource handle.
/// </summary>
/// <param name="resourceClass">The resource class.</param>
/// <param name="register">The register the handle binds.</param>
/// <param name="resource">The resource range, when it is known.</param>
internal sealed class DxilHandleSlot(DxilResourceClass resourceClass, int register, DxilResource? resource) : DxilValueSlot
{
	/// <summary>
	/// The resource class.
	/// </summary>
	public DxilResourceClass Class { get; } = resourceClass;

	/// <summary>
	/// The register the handle binds.
	/// </summary>
	public int Register { get; } = register;

	/// <summary>
	/// The resource range, when it is known.
	/// </summary>
	public DxilResource? Resource { get; } = resource;
}

/// <summary>
/// A pointer into a local array, which is kept in an indexable temporary register with one scalar per element.
/// </summary>
/// <param name="array">The indexable temporary register.</param>
/// <param name="index">The constant part of the element index.</param>
/// <param name="relative">The dynamic part of the element index, or null.</param>
internal sealed class DxilPointerSlot(int array, int index, UsilOperand? relative) : DxilValueSlot
{
	/// <summary>
	/// The indexable temporary register.
	/// </summary>
	public int Array { get; } = array;

	/// <summary>
	/// The constant part of the element index.
	/// </summary>
	public int Index { get; } = index;

	/// <summary>
	/// The dynamic part of the element index, or null.
	/// </summary>
	public UsilOperand? Relative { get; } = relative;
}
