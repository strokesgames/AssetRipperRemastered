using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// A constant buffer read of one register of a 4x4 matrix parameter, before <see cref="UsilCBufferMetadder"/> names it.
/// </summary>
/// <remarks>
/// HLSL stores matrices in constant buffers column by column, so register <see cref="Column"/> of the matrix holds the
/// column's rows and the read's mask selects rows. The lookup uses the same parameter search as the metadder, so the name
/// written for the whole matrix is the one the metadder writes for its elements. Reads the metadder names through a struct
/// (instanced arrays) are not resolved.
/// </remarks>
internal sealed class UsilMatrixColumn
{
	private UsilMatrixColumn(UsilOperand read, ConstantBufferParameter parameter, int elementRegister, int column)
	{
		Read = read;
		Parameter = parameter;
		ElementRegister = elementRegister;
		Column = column;
	}

	/// <summary>
	/// The constant buffer read.
	/// </summary>
	public UsilOperand Read { get; }

	/// <summary>
	/// The matrix parameter.
	/// </summary>
	public ConstantBufferParameter Parameter { get; }

	/// <summary>
	/// The constant register of the first column of the matrix (or of the array element) in the buffer.
	/// </summary>
	public int ElementRegister { get; }

	/// <summary>
	/// The column the register holds, 0 to 3.
	/// </summary>
	public int Column { get; }

	/// <summary>
	/// The rows the read selects, one per lane.
	/// </summary>
	public int[] Rows => Read.Mask;

	/// <summary>
	/// Resolves <paramref name="operand"/> as a column of a 4x4 matrix.
	/// </summary>
	/// <returns>The column, or null when the operand is not a plain read of a 4x4 matrix register.</returns>
	public static UsilMatrixColumn? TryResolve(UsilOperand operand, ShaderParameters parameters)
	{
		if (operand.OperandType != UsilOperandType.ConstantBuffer || operand.MetadataNameAssigned || operand.Negative || operand.AbsoluteValue
			|| operand.Mask.Length == 0 || operand.Children.Length > 0)
		{
			return null;
		}
		ConstantBuffer? buffer = UsilCBufferMetadder.FindBuffer(parameters, operand.RegisterIndex);
		if (buffer is null || IsStructRead(buffer, operand))
		{
			return null;
		}
		ConstantBufferParameter? parameter = null;
		foreach (int component in operand.Mask)
		{
			if (component is < 0 or > 3)
			{
				return null;
			}
			int address = checked(operand.ArrayIndex * 16 + component * 4);
			if (!UsilCBufferMetadder.TryFindParameter(buffer, address, out ConstantBufferParameter? found, out _))
			{
				return null;
			}
			if (parameter is not null && !ReferenceEquals(parameter, found))
			{
				return null;
			}
			parameter = found;
		}
		if (parameter is null || !parameter.IsMatrix || parameter.Rows != 4 || parameter.Columns != 4 || parameter.Index % 16 != 0)
		{
			return null;
		}
		if (operand.ArrayRelative is not null && (parameter.ArraySize == 0 || !IsPlainIndex(operand.ArrayRelative)))
		{
			return null;
		}
		int offset = operand.ArrayIndex - parameter.Index / 16;
		if (offset < 0)
		{
			return null;
		}
		int elementRegister = operand.ArrayIndex - offset % 4;
		return new UsilMatrixColumn(operand, parameter, elementRegister, offset % 4);
	}

	/// <summary>
	/// Whether two columns belong to the same matrix: the same parameter and element, and for a dynamically indexed array
	/// the same index register, which <paramref name="sameIndex"/> checks.
	/// </summary>
	public bool IsSameMatrix(UsilMatrixColumn other, Func<UsilOperand, UsilOperand, bool> sameIndex)
	{
		if (!ReferenceEquals(Parameter, other.Parameter) || ElementRegister != other.ElementRegister || Read.RegisterIndex != other.Read.RegisterIndex)
		{
			return false;
		}
		if (Read.ArrayRelative is null || other.Read.ArrayRelative is null)
		{
			return Read.ArrayRelative is null && other.Read.ArrayRelative is null;
		}
		return sameIndex(Read.ArrayRelative, other.Read.ArrayRelative);
	}

	/// <summary>
	/// Creates the operand that names the whole matrix, as the metadder names its elements.
	/// </summary>
	/// <remarks>
	/// The operand keeps the relative index of a dynamically indexed array, which is not written but lets the analyses see
	/// the register read; the name holds the index text, as the metadder writes it.
	/// </remarks>
	public UsilOperand CreateMatrixOperand()
	{
		int element = (ElementRegister - Parameter.Index / 16) / 4;
		string name = Parameter.Name;
		if (Parameter.ArraySize > 0)
		{
			string elementText = element.ToString(CultureInfo.InvariantCulture);
			if (Read.ArrayRelative is { } relative)
			{
				string relativeText = $"{relative.ToIndexString()} / 4";
				elementText = element == 0 ? relativeText : $"{relativeText} + {elementText}";
			}
			name = $"{name}[{elementText}]";
		}
		UsilOperand matrix = new();
		matrix.OperandType = UsilOperandType.Matrix;
		matrix.RegisterIndex = Read.RegisterIndex;
		matrix.ArrayIndex = 0;
		matrix.ArrayRelative = Read.ArrayRelative is null ? null : new UsilOperand(Read.ArrayRelative);
		matrix.Mask = [0, 1, 2, 3];
		matrix.DisplayMask = false;
		matrix.TransposeMatrix = true;
		matrix.MetadataName = name;
		matrix.MetadataNameAssigned = true;
		matrix.MetadataNameWithArray = false;
		matrix.ValueKind = UsilValueKind.Float;
		return matrix;
	}

	/// <summary>
	/// Whether the metadder names the read through a struct of the buffer, see <see cref="UsilCBufferMetadder"/>.
	/// </summary>
	private static bool IsStructRead(ConstantBuffer buffer, UsilOperand operand)
	{
		foreach (StructParameter structParameter in buffer.Structs)
		{
			int strideRegisters = Math.Max((structParameter.Size + 15) / 16, 1);
			int elementCount = Math.Max(structParameter.ArraySize, 1);
			int registerOffset = operand.ArrayIndex - structParameter.Index / 16;
			if (registerOffset >= 0 && (operand.ArrayRelative is not null || registerOffset < strideRegisters * elementCount))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a relative index is a single register lane without modifiers.
	/// </summary>
	private static bool IsPlainIndex(UsilOperand relative)
	{
		return relative.OperandType is UsilOperandType.TempRegister or UsilOperandType.InputRegister
			&& relative.Mask.Length == 1 && !relative.Negative && !relative.AbsoluteValue && relative.ArrayRelative is null && relative.LaneStorage is null;
	}
}
