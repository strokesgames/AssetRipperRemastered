using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Rebuilds <c>mul(M, v)</c> from the multiply-add chain the compiler emits for it, where each column of a 4x4 constant
/// buffer matrix is scaled by one component of the vector.
/// </summary>
/// <remarks>
/// <para>
/// The Direct3D compiler lowers <c>mul(M, float4(p, 1.0))</c> to <c>mul r, p.yyyy, M[1]</c>, <c>mad r, M[0], p.xxxx, r</c>,
/// <c>mad r, M[2], p.zzzz, r</c>, <c>add r, r, M[3]</c>: the columns in the order 1, 0, 2, 3, the last one either added as is
/// (the vector's w is 1) or scaled by the fourth component. Only that exact order is matched, so the rebuilt call compiles
/// to the same instructions and rounds the same way. Chains of three columns become <c>mul((float3x3)M, v)</c> or
/// <c>mul((float4x3)M, v)</c>, which compile to the same three instructions.
/// </para>
/// <para>
/// Every intermediate result must be read only by the next instruction of the chain, the vector must not change while the
/// chain runs and the chain must be in one block. Programs that need DXC (Shader Model 6 features) are skipped, because
/// DXC adds the columns in another order.
/// </para>
/// </remarks>
internal sealed class UsilMatrixVectorIdiom : IUsilOptimizer
{
	/// <summary>
	/// The columns in the order the compiler adds them.
	/// </summary>
	private static readonly int[] ColumnOrder = [1, 0, 2, 3];

	/// <inheritdoc/>
	public bool Run(UShaderProgram shader, ShaderParameters shaderParameters)
	{
		if (shader.RequiredFeatures.Count > 0)
		{
			return false;
		}
		UsilDefUse? defUse = UsilDefUse.Analyze(shader.Instructions);
		if (defUse is null)
		{
			return false;
		}
		List<UsilInstruction?> result = [.. shader.Instructions];
		bool[] used = new bool[shader.Instructions.Count];
		bool changed = false;
		for (int i = 0; i < shader.Instructions.Count; i++)
		{
			if (used[i] || defUse.IsInCompilerChosenBranch(i) || !TryMatch(defUse, shaderParameters, i, out Match? match))
			{
				continue;
			}
			if (match.Indices.Any(index => used[index]))
			{
				continue;
			}
			foreach (int index in match.Indices)
			{
				used[index] = true;
				result[index] = null;
			}
			result[match.Indices[^1]] = match.Replacement;
			changed = true;
		}
		if (changed)
		{
			UsilChains.Compact(result, shader.Instructions);
		}
		return changed;
	}

	/// <summary>
	/// A matched chain: its instruction indices in order and the instruction that replaces the last one.
	/// </summary>
	private sealed record class Match(int[] Indices, UsilInstruction Replacement);

	/// <summary>
	/// One term of the chain: the column read and the vector component read that scales it.
	/// </summary>
	private sealed record class Term(UsilMatrixColumn Column, UsilOperand? Scale, int Index);

	private static bool TryMatch(UsilDefUse defUse, ShaderParameters parameters, int start, [NotNullWhen(true)] out Match? match)
	{
		match = null;
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction first = instructions[start];
		if (!UsilChains.IsPlainFloatOperation(first, UsilInstructionType.Multiply)
			|| !TrySplitProduct(first.SrcOperands[0], first.SrcOperands[1], parameters, start, out Term? firstTerm)
			|| firstTerm.Column.Column != ColumnOrder[0])
		{
			return false;
		}
		int width = first.DestOperand!.Mask.Length;
		List<Term> terms = [firstTerm];
		List<int> indices = [start];
		bool constantLast = false;
		int current = start;
		while (terms.Count < 4)
		{
			if (!TryFindNext(defUse, current, out int next))
			{
				break;
			}
			UsilInstruction instruction = instructions[next];
			if (instruction.DestOperand!.Mask.Length != width)
			{
				break;
			}
			Term? term = null;
			if (UsilChains.IsPlainFloatOperation(instruction, UsilInstructionType.MultiplyAdd, false) && UsilChains.ReadsResultOf(defUse, instruction.SrcOperands[2], current)
				&& UsilChains.IsOnlyReadBy(defUse, current, instruction.SrcOperands[2]))
			{
				if (!TrySplitProduct(instruction.SrcOperands[0], instruction.SrcOperands[1], parameters, next, out term))
				{
					break;
				}
			}
			else if (UsilChains.IsPlainFloatOperation(instruction, UsilInstructionType.Add, false))
			{
				for (int side = 0; side < 2 && term is null; side++)
				{
					UsilOperand link = instruction.SrcOperands[side];
					UsilOperand other = instruction.SrcOperands[1 - side];
					if (!UsilChains.ReadsResultOf(defUse, link, current) || !UsilChains.IsOnlyReadBy(defUse, current, link))
					{
						continue;
					}
					if (terms.Count == 3 && UsilMatrixColumn.TryResolve(other, parameters) is { } column)
					{
						// The last column added as is: the vector's w is 1.
						term = new Term(column, null, next);
						constantLast = true;
					}
					else if (FindProduct(defUse, next, other) is int product
						&& TrySplitProduct(instructions[product].SrcOperands[0], instructions[product].SrcOperands[1], parameters, product, out Term? separate))
					{
						// A multiply and an add, as converters write a program without multiply-adds (SPIR-V); the compiler
						// contracts them to the same multiply-add.
						term = separate;
						indices.Add(product);
					}
				}
			}
			if (term is null || term.Column.Column != ColumnOrder[terms.Count])
			{
				break;
			}
			terms.Add(term);
			indices.Add(next);
			current = next;
			if (constantLast)
			{
				break;
			}
		}
		if (terms.Count < 3 || !defUse.InSameBlock(start, current) || !AreConsistent(defUse, terms, width, indices.Where(i => i != current).ToArray()))
		{
			return false;
		}

		UsilInstruction last = instructions[current];
		int[] rows = terms[0].Column.Rows;
		// The vector lists, by column, the component that scales the column.
		UsilOperand vector = new(terms[0].Scale!);
		vector.Mask = [.. terms.Where(t => t.Scale is not null).OrderBy(t => t.Column.Column).Select(t => t.Scale!.Mask[0])];
		string template;
		int resultWidth;
		if (terms.Count == 4)
		{
			template = constantLast ? "mul({0}, float4({1}, 1.0))" : "mul({0}, {1})";
			resultWidth = 4;
		}
		else
		{
			resultWidth = rows.Any(r => r == 3) ? 4 : 3;
			template = resultWidth == 4 ? "mul((float4x3){0}, {1})" : "mul((float3x3){0}, {1})";
		}
		string swizzle = GetSwizzle(rows, resultWidth);
		UsilOperand matrix = terms[0].Column.CreateMatrixOperand();
		match = new Match([.. indices], UsilChains.CreateCall(last, "mul", template + swizzle, [matrix, vector]));
		return true;
	}

	/// <summary>
	/// The instruction that reads the result of instruction <paramref name="index"/>, when there is exactly one.
	/// </summary>
	private static bool TryFindNext(UsilDefUse defUse, int index, out int next)
	{
		next = -1;
		foreach (UsilUse use in defUse.GetUses(index))
		{
			if (use.Nested || (next >= 0 && next != use.InstructionIndex))
			{
				next = -1;
				return false;
			}
			next = use.InstructionIndex;
		}
		return next > index;
	}

	/// <summary>
	/// The multiply whose result <paramref name="operand"/> of instruction <paramref name="index"/> reads, when that operand
	/// is its only reader and both are in one block.
	/// </summary>
	private static int? FindProduct(UsilDefUse defUse, int index, UsilOperand operand)
	{
		if (operand.OperandType != UsilOperandType.TempRegister || operand.Mask.Length == 0
			|| defUse.GetReachingDefinitions(operand, 0) is not { Count: 1 } definitions)
		{
			return null;
		}
		int product = definitions.First() / 4;
		return product < index && defUse.InSameBlock(product, index)
			&& UsilChains.IsPlainFloatOperation(defUse.Instructions[product], UsilInstructionType.Multiply)
			&& UsilChains.ReadsResultOf(defUse, operand, product) && UsilChains.IsOnlyReadBy(defUse, product, operand)
			? product
			: null;
	}

	/// <summary>
	/// Splits a product into a matrix column and a broadcast vector component, in either order.
	/// </summary>
	private static bool TrySplitProduct(UsilOperand a, UsilOperand b, ShaderParameters parameters, int index, [NotNullWhen(true)] out Term? term)
	{
		term = null;
		for (int side = 0; side < 2; side++)
		{
			UsilOperand columnRead = side == 0 ? a : b;
			UsilOperand scale = side == 0 ? b : a;
			if (UsilMatrixColumn.TryResolve(columnRead, parameters) is { } column && IsBroadcast(scale) && scale.Mask.Length == columnRead.Mask.Length)
			{
				term = new Term(column, scale, index);
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether an operand reads one component of a register or constant in every lane, with no modifiers.
	/// </summary>
	private static bool IsBroadcast(UsilOperand operand)
	{
		if (operand.IsImmediate || operand.Negative || operand.AbsoluteValue || !UsilChains.IsMovableValue(operand) || operand.MetadataNameAssigned)
		{
			return false;
		}
		return operand.Mask.Length > 0 && operand.Mask.All(c => c == operand.Mask[0]);
	}

	/// <summary>
	/// Whether the terms read one matrix with the same rows and one vector, and the vector does not change while the
	/// chain runs.
	/// </summary>
	private static bool AreConsistent(UsilDefUse defUse, List<Term> terms, int width, IReadOnlyCollection<int> removed)
	{
		Term first = terms[0];
		HashSet<int> components = [];
		foreach (Term term in terms)
		{
			if (term.Column.Rows.Length != width || !term.Column.Rows.AsSpan().SequenceEqual(first.Column.Rows)
				|| !term.Column.IsSameMatrix(first.Column, (x, y) => UsilChains.ReadSameValue(defUse, x, first.Index, y, term.Index)))
			{
				return false;
			}
			if (term.Scale is null)
			{
				continue;
			}
			UsilOperand scale = term.Scale;
			UsilOperand reference = first.Scale!;
			if (scale.OperandType != reference.OperandType || scale.RegisterIndex != reference.RegisterIndex || scale.ArrayIndex != reference.ArrayIndex
				|| scale.IntegerStorage != reference.IntegerStorage || scale.ValueKind != reference.ValueKind || !components.Add(scale.Mask[0])
				|| (scale.ArrayRelative is null) != (reference.ArrayRelative is null)
				|| (scale.ArrayRelative is not null && !UsilChains.AreSameRead(scale.ArrayRelative, reference.ArrayRelative!)))
			{
				return false;
			}
			// The component is read at the last instruction instead, so it must have the same value there.
			if (!UsilChains.IsPreservedAt(defUse, scale, term.Index, terms[^1].Index, removed))
			{
				return false;
			}
		}
		// A dynamic matrix index is read at the last instruction instead, too.
		return first.Column.Read.ArrayRelative is null || UsilChains.IsPreservedAt(defUse, first.Column.Read.ArrayRelative, first.Index, terms[^1].Index, removed);
	}

	/// <summary>
	/// The swizzle that selects <paramref name="rows"/> from a result of <paramref name="resultWidth"/> components, or an
	/// empty string for all of them in order.
	/// </summary>
	private static string GetSwizzle(int[] rows, int resultWidth)
	{
		if (rows.Length == resultWidth && rows.Select((r, i) => r == i).All(b => b))
		{
			return string.Empty;
		}
		return $".{string.Concat(rows.Select(r => UsilConstants.MaskChars[r]))}";
	}
}
