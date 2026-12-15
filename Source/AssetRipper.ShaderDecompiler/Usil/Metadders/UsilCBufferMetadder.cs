using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.ShaderDecompiler.Usil.Metadders;

/// <summary>
/// Replaces constant buffer register reads (cb#[n].xyzw) with the names of the Unity parameters stored there.
/// </summary>
/// <remarks>
/// A read that spans several parameters becomes a <see cref="UsilOperandType.Multiple"/> operand whose parts follow the swizzle order.
/// Matrix rows become element accessors. A dynamically indexed matrix array keeps its relative index, divided by the rows per element.
/// </remarks>
internal sealed class UsilCBufferMetadder : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		foreach (UsilInstruction instruction in shader.Instructions)
		{
			if (instruction.DestOperand is not null)
			{
				UseMetadata(instruction.DestOperand, shaderParameters);
			}
			foreach (UsilOperand operand in instruction.SrcOperands)
			{
				UseMetadata(operand, shaderParameters);
			}
		}
		return true;
	}

	internal static ConstantBuffer? FindBuffer(ShaderParameters shaderParameters, int register)
	{
		ConstantBuffer? buffer = shaderParameters.FindConstantBufferByRegister(register);
		if (buffer is not null)
		{
			return buffer;
		}

		// Without a binding table the register number is the best guess for the buffer index.
		if (shaderParameters.ConstantBufferBindings.Count == 0 && register >= 0 && register < shaderParameters.ConstantBuffers.Count)
		{
			return shaderParameters.ConstantBuffers[register];
		}
		return null;
	}

	private static void UseMetadata(UsilOperand operand, ShaderParameters shaderParameters)
	{
		if (operand.ArrayRelative is not null)
		{
			UseMetadata(operand.ArrayRelative, shaderParameters);
		}

		if (operand.OperandType != UsilOperandType.ConstantBuffer)
		{
			return;
		}

		ConstantBuffer? constantBuffer = FindBuffer(shaderParameters, operand.RegisterIndex);
		if (constantBuffer is null)
		{
			return;
		}

		if (TryApplyStruct(operand, constantBuffer))
		{
			return;
		}

		int registerIndex = operand.ArrayIndex;

		// One entry per swizzle lane, in lane order.
		List<(ConstantBufferParameter Parameter, int Component)> lanes = new(operand.Mask.Length);
		foreach (int component in operand.Mask)
		{
			int address = registerIndex * 16 + component * 4;
			if (TryFindParameter(constantBuffer, address, out ConstantBufferParameter? parameter, out int parameterComponent))
			{
				lanes.Add((parameter, parameterComponent));
			}
			else
			{
				// Unknown lanes keep the register form, which still compiles against an untyped buffer.
				return;
			}
		}

		if (lanes.Count == 0)
		{
			return;
		}

		bool singleParameter = lanes.All(l => ReferenceEquals(l.Parameter, lanes[0].Parameter));
		if (singleParameter)
		{
			ApplyParameter(operand, lanes[0].Parameter, lanes.Select(l => l.Component).ToArray());
			return;
		}

		// Split into runs of consecutive lanes that read the same parameter.
		List<UsilOperand> children = [];
		int start = 0;
		while (start < lanes.Count)
		{
			int end = start + 1;
			while (end < lanes.Count && ReferenceEquals(lanes[end].Parameter, lanes[start].Parameter))
			{
				end++;
			}

			UsilOperand child = new(operand);
			child.Negative = false;
			child.AbsoluteValue = false;
			ApplyParameter(child, lanes[start].Parameter, lanes.Skip(start).Take(end - start).Select(l => l.Component).ToArray());
			children.Add(child);
			start = end;
		}

		operand.OperandType = UsilOperandType.Multiple;
		operand.Children = [.. children];
	}

	/// <summary>
	/// The storage type of a constant buffer parameter.
	/// </summary>
	public static UsilValueKind GetValueKind(ShaderParamType type)
	{
		return type switch
		{
			ShaderParamType.Int or ShaderParamType.Short => UsilValueKind.Int,
			ShaderParamType.UInt => UsilValueKind.UInt,
			ShaderParamType.Bool => UsilValueKind.Bool,
			_ => UsilValueKind.Float,
		};
	}

	private static void ApplyParameter(UsilOperand operand, ConstantBufferParameter parameter, int[] components)
	{
		int parameterRegister = parameter.Index / 16;
		operand.ValueKind = GetValueKind(parameter.Type);
		int rowsPerElement = Math.Max(parameter.Rows, parameter.Columns);
		operand.ArrayIndex -= parameterRegister;

		if (parameter.IsMatrix)
		{
			operand.OperandType = UsilOperandType.Matrix;
			operand.TransposeMatrix = true;
			if (parameter.ArraySize > 0)
			{
				if (operand.ArrayRelative is not null)
				{
					// cb[rel + n]: the element index is rel / rows (rel is a multiple of the row count) plus n / rows, the row is n % rows.
					int constantElement = operand.ArrayIndex / rowsPerElement;
					int row = operand.ArrayIndex % rowsPerElement;
					operand.ArrayRelativeDivisor = rowsPerElement;
					operand.ArrayIndex = row;
					operand.MetadataName = constantElement == 0
						? $"{parameter.Name}[{operand.ArrayRelative.ToIndexString()} / {rowsPerElement}]"
						: $"{parameter.Name}[{operand.ArrayRelative.ToIndexString()} / {rowsPerElement} + {constantElement}]";
					operand.ArrayRelative = null;
					operand.MetadataNameWithArray = false;
				}
				else
				{
					int element = operand.ArrayIndex / rowsPerElement;
					operand.ArrayIndex %= rowsPerElement;
					operand.MetadataName = $"{parameter.Name}[{element}]";
					operand.MetadataNameWithArray = false;
				}
			}
			else
			{
				operand.MetadataName = parameter.Name;
				operand.MetadataNameWithArray = false;
			}
			operand.Mask = components;
			operand.MetadataNameAssigned = true;
			return;
		}

		operand.Mask = components;
		operand.MetadataName = parameter.Name;
		operand.MetadataNameAssigned = true;
		// A one-element array is declared as an array too, so its element must be indexed.
		operand.MetadataNameWithArray = parameter.ArraySize > 0;
		if (!operand.MetadataNameWithArray)
		{
			operand.ArrayRelative = null;
		}

		int componentCount = parameter.Columns == 1 ? parameter.Rows : parameter.Columns;
		if (components.Length == componentCount && components.AsSpan().SequenceEqual(Enumerable.Range(0, componentCount).ToArray()))
		{
			operand.DisplayMask = false;
		}
	}

	internal static bool TryFindParameter(ConstantBuffer constantBuffer, int address, [NotNullWhen(true)] out ConstantBufferParameter? result, out int component)
	{
		foreach (ConstantBufferParameter parameter in constantBuffer.Parameters)
		{
			if (TryMatch(parameter, address, out component))
			{
				result = parameter;
				return true;
			}
		}
		result = null;
		component = 0;
		return false;
	}

	/// <summary>
	/// Names a read from an array of structs, such as the per-instance data of instanced constant buffers.
	/// </summary>
	/// <remarks>
	/// The dynamic index of <c>cb[rel + n]</c> counts registers, so the element is <c>rel / stride</c> and the constant part
	/// selects the member inside the element. Member offsets are relative to the start of the struct.
	/// </remarks>
	private static bool TryApplyStruct(UsilOperand operand, ConstantBuffer constantBuffer)
	{
		foreach (StructParameter structParameter in constantBuffer.Structs)
		{
			// Array elements start on a register boundary, so a struct whose size is not a multiple of 16 still strides whole registers.
			int strideRegisters = Math.Max((structParameter.Size + 15) / 16, 1);
			int startRegister = structParameter.Index / 16;
			int elementCount = Math.Max(structParameter.ArraySize, 1);
			int registerOffset = operand.ArrayIndex - startRegister;
			if (registerOffset < 0 || (operand.ArrayRelative is null && registerOffset >= strideRegisters * elementCount))
			{
				continue;
			}

			int constantElement = registerOffset / strideRegisters;
			int memberRegister = registerOffset % strideRegisters;
			ConstantBufferParameter? member = null;
			List<int> components = new(operand.Mask.Length);
			List<string> laneMembers = new(operand.Mask.Length);
			foreach (int lane in operand.Mask)
			{
				int address = memberRegister * 16 + lane * 4;
				ConstantBufferParameter? laneMember = null;
				int laneComponent = 0;
				foreach (ConstantBufferParameter candidate in structParameter.Parameters)
				{
					ConstantBufferParameter relative = ToStructRelative(candidate, structParameter);
					if (TryMatch(relative, address, out laneComponent))
					{
						laneMember = relative;
						break;
					}
				}
				if (laneMember is null)
				{
					return false;
				}
				member ??= laneMember;
				laneMembers.Add(laneMember.Name);
				components.Add(laneComponent);
			}
			if (member is null)
			{
				return false;
			}
			if (laneMembers.Any(name => !string.Equals(name, member.Name, StringComparison.Ordinal)))
			{
				return TryApplyStructMembers(operand, constantBuffer, laneMembers);
			}

			string memberName = member.Name.StartsWith(structParameter.Name + ".", StringComparison.Ordinal)
				? member.Name[(structParameter.Name.Length + 1)..]
				: member.Name;
			string element;
			if (operand.ArrayRelative is not null)
			{
				string relative = strideRegisters == 1 ? operand.ArrayRelative.ToIndexString() : $"{operand.ArrayRelative.ToIndexString()} / {strideRegisters}";
				element = constantElement == 0 ? relative : $"{relative} + {constantElement}";
			}
			else
			{
				element = constantElement.ToString(System.Globalization.CultureInfo.InvariantCulture);
			}
			string baseName = structParameter.ArraySize > 0 || operand.ArrayRelative is not null ? $"{structParameter.Name}[{element}]" : structParameter.Name;

			operand.ArrayRelative = null;
			operand.MetadataNameWithArray = false;
			operand.MetadataNameAssigned = true;
			operand.Mask = [.. components];
			operand.ValueKind = GetValueKind(member.Type);
			if (member.IsMatrix)
			{
				operand.OperandType = UsilOperandType.Matrix;
				operand.TransposeMatrix = true;
				operand.ArrayIndex = memberRegister - member.Index / 16;
				operand.MetadataName = member.ArraySize > 0
					? $"{baseName}.{memberName}[{operand.ArrayIndex / Math.Max(member.Rows, member.Columns)}]"
					: $"{baseName}.{memberName}";
				operand.ArrayIndex %= Math.Max(Math.Max(member.Rows, member.Columns), 1);
			}
			else
			{
				operand.MetadataName = member.ArraySize > 0
					? $"{baseName}.{memberName}[{memberRegister - member.Index / 16}]"
					: $"{baseName}.{memberName}";
				int componentCount = member.Columns == 1 ? member.Rows : member.Columns;
				if (components.Count == componentCount && components.SequenceEqual(Enumerable.Range(0, componentCount)))
				{
					operand.DisplayMask = false;
				}
			}
			return true;
		}
		return false;
	}

	/// <summary>
	/// Names a read from an array of structs whose lanes span several members, such as <c>cb3[rel].wz</c> reading two
	/// per-instance floats, as one part per run of lanes that read the same member.
	/// </summary>
	/// <remarks>
	/// Without this the read keeps its register form, which does not compile because the buffer is declared with its member names.
	/// </remarks>
	/// <param name="operand">The read, which becomes a <see cref="UsilOperandType.Multiple"/> operand.</param>
	/// <param name="constantBuffer">The buffer that holds the struct array.</param>
	/// <param name="laneMembers">The member each lane of the read selects, in lane order.</param>
	private static bool TryApplyStructMembers(UsilOperand operand, ConstantBuffer constantBuffer, List<string> laneMembers)
	{
		List<UsilOperand> children = [];
		int start = 0;
		while (start < laneMembers.Count)
		{
			int end = start + 1;
			while (end < laneMembers.Count && string.Equals(laneMembers[end], laneMembers[start], StringComparison.Ordinal))
			{
				end++;
			}

			UsilOperand child = new(operand);
			child.Negative = false;
			child.AbsoluteValue = false;
			child.Mask = operand.Mask[start..end];
			if (!TryApplyStruct(child, constantBuffer))
			{
				return false;
			}
			children.Add(child);
			start = end;
		}

		operand.OperandType = UsilOperandType.Multiple;
		operand.Children = [.. children];
		operand.ArrayRelative = null;
		return true;
	}

	private static ConstantBufferParameter ToStructRelative(ConstantBufferParameter member, StructParameter structParameter)
	{
		// Members normally store offsets relative to the struct; convert absolute offsets just in case.
		if (member.Index < structParameter.Size || structParameter.Index == 0)
		{
			return member;
		}
		return new ConstantBufferParameter(member.Name, member.Type, member.Rows, member.Columns, member.IsMatrix, member.ArraySize, member.Index - structParameter.Index);
	}

	private static bool TryMatch(ConstantBufferParameter parameter, int address, out int component)
	{
		component = 0;
		int start = parameter.Index;
		int elementCount = parameter.ArraySize == 0 ? 1 : parameter.ArraySize;
		int registersPerElement = parameter.IsMatrix ? Math.Max(parameter.Rows, parameter.Columns) : 1;
		// Array elements and matrix rows are each padded to a full 16-byte register; the last one is not.
		int end = parameter.IsMatrix || elementCount > 1
			? start + (elementCount * registersPerElement - 1) * 16 + ComponentBytes(parameter)
			: start + ComponentBytes(parameter);
		if (address < start || address >= end)
		{
			return false;
		}

		int offset = address - start;
		int registerOffset = offset / 16;
		int componentOffset = (offset % 16) / 4;
		if (parameter.IsMatrix)
		{
			component = componentOffset;
			return true;
		}
		if (elementCount > 1)
		{
			int vectorSize = ComponentBytes(parameter) / 4;
			component = componentOffset;
			return componentOffset < vectorSize && registerOffset < elementCount;
		}
		component = offset / 4;
		return true;
	}

	private static int ComponentBytes(ConstantBufferParameter parameter)
	{
		if (parameter.IsMatrix)
		{
			return Math.Max(Math.Max(parameter.Rows, parameter.Columns), 1) * 4;
		}
		int components = parameter.Columns == 1 ? parameter.Rows : parameter.Rows * parameter.Columns;
		return Math.Max(components, 1) * 4;
	}
}
