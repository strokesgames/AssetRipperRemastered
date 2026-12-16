using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Rebuilds <c>mul(v, M)</c> from the dot products the compiler emits for it, one per result component, each of the
/// vector with one column of a 4x4 constant buffer matrix.
/// </summary>
/// <remarks>
/// <para>
/// The Direct3D compiler lowers <c>mul(n, (float3x3)M)</c>, the usual transform of a normal by the inverse transpose
/// matrix, to <c>dp3 r.x, n, M[0].xyz</c>, <c>dp3 r.y, n, M[1].xyz</c>, <c>dp3 r.z, n, M[2].xyz</c>. Consecutive dot
/// products of the same vector with different columns of one matrix, written to different components of one register,
/// become one call that writes them at the last dot product. A dot product is one instruction whatever the order of its
/// operands, so the rebuilt call compiles to the same instructions.
/// </para>
/// <para>
/// The components written by the earlier dot products must not be read before the last one, and the vector must not
/// change in between.
/// </para>
/// </remarks>
internal sealed class UsilVectorMatrixIdiom : IUsilOptimizer
{
	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		UsilDefUse? defUse = UsilDefUse.Analyze(shader.Instructions);
		if (defUse is null)
		{
			return false;
		}
		List<UsilInstruction> instructions = shader.Instructions;
		List<UsilInstruction?> result = [.. instructions];
		bool changed = false;
		int i = 0;
		while (i < instructions.Count)
		{
			UsilInstruction? replacement = null;
			int end = defUse.IsInCompilerChosenBranch(i) ? i + 1 : TryMatch(defUse, shaderParameters, i, out replacement);
			if (replacement is null)
			{
				i++;
				continue;
			}
			for (int index = i; index < end; index++)
			{
				result[index] = null;
			}
			result[end - 1] = replacement;
			changed = true;
			i = end;
		}
		if (changed)
		{
			UsilChains.Compact(result, instructions);
		}
		return changed;
	}

	/// <summary>
	/// One dot product of the group: its instruction, the vector, the column and the destination component.
	/// </summary>
	private sealed record class Product(int Index, UsilOperand Vector, UsilMatrixColumn Column, int Component);

	/// <summary>
	/// Matches the longest group of dot products that starts at <paramref name="start"/>.
	/// </summary>
	/// <returns>The index after the group.</returns>
	private static int TryMatch(UsilDefUse defUse, ShaderParameters parameters, int start, out UsilInstruction? replacement)
	{
		replacement = null;
		List<UsilInstruction> instructions = defUse.Instructions;
		if (!TryGetProduct(instructions, parameters, start, out Product? first))
		{
			return start + 1;
		}
		List<Product> group = [first];
		HashSet<int> columns = [first.Column.Column];
		HashSet<int> components = [first.Component];
		int vectorWidth = first.Vector.Mask.Length;
		UsilOperand firstDest = instructions[start].DestOperand!;
		for (int next = start + 1; next < instructions.Count && group.Count < 4; next++)
		{
			if (!TryGetProduct(instructions, parameters, next, out Product? product))
			{
				break;
			}
			UsilOperand dest = instructions[next].DestOperand!;
			if (dest.OperandType != firstDest.OperandType || dest.RegisterIndex != firstDest.RegisterIndex || dest.IntegerStorage != firstDest.IntegerStorage
				|| instructions[next].InstructionType != instructions[start].InstructionType
				|| !columns.Add(product.Column.Column) || !components.Add(product.Component)
				|| !product.Column.IsSameMatrix(first.Column, (x, y) => UsilChains.ReadSameValue(defUse, x, start, y, next))
				|| !product.Column.Rows.AsSpan().SequenceEqual(first.Column.Rows)
				|| !UsilChains.ReadSameValue(defUse, first.Vector, start, product.Vector, next))
			{
				break;
			}
			group.Add(product);
		}
		if (group.Count < 2)
		{
			return start + 1;
		}
		int last = group[^1].Index;
		if (!defUse.InSameBlock(start, last))
		{
			return start + 1;
		}
		// The earlier results are written at the last dot product instead, so nothing may read them before it.
		if (firstDest.OperandType != UsilOperandType.TempRegister && ReadsRegister(instructions, firstDest, start, last))
		{
			return start + 1;
		}
		foreach (Product product in group.Take(group.Count - 1))
		{
			foreach (UsilUse use in defUse.GetUses(product.Index, product.Component))
			{
				if (use.InstructionIndex <= last)
				{
					return start + 1;
				}
			}
		}

		// The rows of the vector times columns of the matrix: the cast keeps the rows the dot products read and the columns they use.
		List<Product> ordered = [.. group.OrderBy(p => p.Component)];
		int resultWidth = ordered.Any(p => p.Column.Column == 3) ? 4 : 3;
		string cast = vectorWidth == 4 && resultWidth == 4 ? string.Empty : $"(float{vectorWidth}x{resultWidth})";
		string swizzle = $".{string.Concat(ordered.Select(p => UsilConstants.MaskChars[p.Column.Column]))}";
		if (ordered.Count == resultWidth && ordered.Select((p, i) => p.Column.Column == i).All(b => b))
		{
			swizzle = string.Empty;
		}
		UsilOperand destination = new(firstDest);
		destination.Mask = [.. ordered.Select(p => p.Component)];
		UsilInstruction lastInstruction = instructions[last];
		UsilInstruction holder = new();
		holder.DestOperand = destination;
		holder.Saturate = lastInstruction.Saturate;
		replacement = UsilChains.CreateCall(holder, "mul", $"mul({{0}}, {cast}{{1}}){swizzle}", [new UsilOperand(first.Vector), first.Column.CreateMatrixOperand()]);
		return last + 1;
	}

	/// <summary>
	/// Whether an instruction from <paramref name="start"/> to <paramref name="end"/> reads the register of <paramref name="dest"/>.
	/// </summary>
	private static bool ReadsRegister(List<UsilInstruction> instructions, UsilOperand dest, int start, int end)
	{
		for (int i = start; i <= end; i++)
		{
			foreach (UsilOperand source in instructions[i].SrcOperands)
			{
				if (Reads(source, dest))
				{
					return true;
				}
			}
		}
		return false;

		static bool Reads(UsilOperand operand, UsilOperand register)
		{
			return (operand.OperandType == register.OperandType && operand.RegisterIndex == register.RegisterIndex)
				|| (operand.ArrayRelative is { } relative && Reads(relative, register))
				|| operand.Children.Any(child => Reads(child, register));
		}
	}

	/// <summary>
	/// Reads instruction <paramref name="index"/> as a dot product of a vector with a matrix column that writes one component.
	/// </summary>
	private static bool TryGetProduct(List<UsilInstruction> instructions, ShaderParameters parameters, int index, [NotNullWhen(true)] out Product? product)
	{
		product = null;
		UsilInstruction instruction = instructions[index];
		if (instruction.InstructionType is not (UsilInstructionType.DotProduct3 or UsilInstructionType.DotProduct4) || instruction.Saturate || instruction.Commented
			|| instruction.DestOperand is not { ArrayRelative: null, LaneStorage: null, Negative: false, AbsoluteValue: false } dest
			|| dest.OperandType is not (UsilOperandType.TempRegister or UsilOperandType.OutputRegister) || dest.Mask.Length != 1)
		{
			return false;
		}
		int width = instruction.InstructionType == UsilInstructionType.DotProduct3 ? 3 : 4;
		for (int side = 0; side < 2; side++)
		{
			UsilOperand columnRead = instruction.SrcOperands[side];
			UsilOperand vector = instruction.SrcOperands[1 - side];
			if (UsilMatrixColumn.TryResolve(columnRead, parameters) is { } column && column.Rows.Length == width
				&& column.Rows.Select((r, i) => r == i).All(b => b)
				&& !vector.IsImmediate && UsilChains.IsMovableValue(vector) && !vector.MetadataNameAssigned && vector.Mask.Length == width)
			{
				product = new Product(index, vector, column, dest.Mask[0]);
				return true;
			}
		}
		return false;
	}
}
