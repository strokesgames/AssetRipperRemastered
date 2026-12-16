using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// Gives the <c>$Globals</c> of the kernels of one compute shader one layout, when the compiler of their graphics API laid it
/// out for each kernel separately.
/// </summary>
/// <remarks>
/// <para>
/// The kernels of a <c>.compute</c> file share its global variables, and the Direct3D compiler lays out every global variable of
/// the file in each kernel's <c>$Globals</c>, in declaration order. The Vulkan, Metal and OpenGL compilers keep only the
/// variables a kernel reads, packed from offset 0, so the same variable has different offsets in different kernels, and the
/// declarations could not be shared. This puts every variable in one layout, in the order the kernels first read them and
/// packed by the HLSL rules, which is the Direct3D layout when the kernels read the variables in their declaration order.
/// </para>
/// <para>
/// Only the declarations change: the converted programs already read the variables by name. A kernel that reads part of
/// <c>$Globals</c> without a name, or two kernels that give a variable different types, keep their own layouts.
/// </para>
/// </remarks>
internal static class ComputeGlobalsLayout
{
	private const string GlobalsName = "$Globals";

	/// <summary>
	/// The parameters of each kernel with the merged <c>$Globals</c>, or null when the layouts cannot be merged.
	/// </summary>
	/// <param name="kernels">The converted programs of the kernels and the parameters they were named from.</param>
	public static List<ShaderParameters>? Merge(IReadOnlyList<(UShaderProgram Program, ShaderParameters Parameters)> kernels)
	{
		List<ConstantBufferParameter> order = [];
		Dictionary<string, ConstantBufferParameter> byName = new(StringComparer.Ordinal);
		int kernelsWithGlobals = 0;
		foreach ((UShaderProgram program, ShaderParameters parameters) in kernels)
		{
			if (FindGlobals(parameters) is not { } globals)
			{
				continue;
			}
			kernelsWithGlobals++;
			if (globals.Structs.Count > 0 || !ReadsByName(program, parameters))
			{
				return null;
			}
			foreach (ConstantBufferParameter parameter in globals.Parameters.OrderBy(p => p.Index))
			{
				if (parameter.Name.Contains('.', StringComparison.Ordinal))
				{
					return null;
				}
				if (byName.TryGetValue(parameter.Name, out ConstantBufferParameter? existing))
				{
					if (existing.Type != parameter.Type || existing.Rows != parameter.Rows || existing.Columns != parameter.Columns
						|| existing.IsMatrix != parameter.IsMatrix || existing.ArraySize != parameter.ArraySize)
					{
						return null;
					}
					continue;
				}
				byName.Add(parameter.Name, parameter);
				order.Add(parameter);
			}
		}
		if (kernelsWithGlobals < 2)
		{
			return null;
		}

		List<ConstantBufferParameter> merged = [];
		int offset = 0;
		foreach (ConstantBufferParameter parameter in order)
		{
			int size = GetSize(parameter);
			bool startsRow = parameter.ArraySize > 0 || parameter.IsMatrix || (offset % 16) + size > 16;
			if (startsRow)
			{
				offset = RoundUp(offset);
			}
			merged.Add(new ConstantBufferParameter(parameter.Name, parameter.Type, parameter.Rows, parameter.Columns, parameter.IsMatrix, parameter.ArraySize, offset));
			offset = checked(offset + size);
		}
		ConstantBuffer layout = new(GlobalsName, RoundUp(offset), false, merged, []);

		List<ShaderParameters> result = [];
		foreach ((UShaderProgram _, ShaderParameters parameters) in kernels)
		{
			if (FindGlobals(parameters) is null)
			{
				result.Add(parameters);
				continue;
			}
			ShaderParameters copy = new();
			copy.LooseParameters = parameters.LooseParameters;
			copy.ConstantBuffers.AddRange(parameters.ConstantBuffers.Select(b => string.Equals(b.Name, GlobalsName, StringComparison.Ordinal) ? layout : b));
			copy.ConstantBufferBindings.AddRange(parameters.ConstantBufferBindings);
			copy.Textures.AddRange(parameters.Textures);
			copy.Buffers.AddRange(parameters.Buffers);
			copy.Uavs.AddRange(parameters.Uavs);
			copy.Samplers.AddRange(parameters.Samplers);
			result.Add(copy);
		}
		return result;
	}

	private static ConstantBuffer? FindGlobals(ShaderParameters parameters)
	{
		return parameters.ConstantBuffers.FirstOrDefault(b => string.Equals(b.Name, GlobalsName, StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether every read of <c>$Globals</c> in the program names a variable, so that the variables' offsets can change.
	/// </summary>
	private static bool ReadsByName(UShaderProgram program, ShaderParameters parameters)
	{
		BufferBinding? binding = parameters.ConstantBufferBindings.FirstOrDefault(b => string.Equals(b.Name, GlobalsName, StringComparison.Ordinal));
		if (binding is null)
		{
			return false;
		}
		foreach (UsilInstruction instruction in program.Instructions)
		{
			foreach (UsilOperand? operand in instruction.SrcOperands.Append(instruction.DestOperand))
			{
				if (operand is not null && !IsNamedOrElsewhere(operand, binding.Index))
				{
					return false;
				}
			}
		}
		return true;
	}

	private static bool IsNamedOrElsewhere(UsilOperand operand, int register)
	{
		if (operand.OperandType is UsilOperandType.ConstantBuffer && operand.RegisterIndex == register && !operand.MetadataNameAssigned)
		{
			return false;
		}
		if (operand.ArrayRelative is { } relative && !IsNamedOrElsewhere(relative, register))
		{
			return false;
		}
		return operand.Children.All(c => IsNamedOrElsewhere(c, register));
	}

	/// <summary>
	/// The bytes a variable occupies: every array element and matrix column but the last fills a 16-byte row.
	/// </summary>
	private static int GetSize(ConstantBufferParameter parameter)
	{
		int elements = Math.Max(parameter.ArraySize, 1);
		if (parameter.IsMatrix)
		{
			int rows = Math.Max(parameter.Rows, parameter.Columns);
			return checked(elements * rows * 16);
		}
		int elementSize = checked(Math.Max(parameter.Rows, 1) * Math.Max(parameter.Columns, 1) * 4);
		return checked((elements - 1) * 16 + elementSize);
	}

	private static int RoundUp(int offset)
	{
		return checked((offset + 15) & ~15);
	}
}
