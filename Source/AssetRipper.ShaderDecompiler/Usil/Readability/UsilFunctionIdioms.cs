using AssetRipper.ShaderDecompiler.Blobs;

namespace AssetRipper.ShaderDecompiler.Usil.Readability;

/// <summary>
/// Rebuilds the HLSL functions the compiler expands into short instruction sequences: <c>normalize</c>, <c>length</c>,
/// <c>distance</c>, <c>lerp</c>, <c>pow</c> and <c>reflect</c>.
/// </summary>
/// <remarks>
/// <para>
/// Each function is matched only in the exact form the Direct3D compiler expands it to, so the rebuilt call compiles to
/// the same instructions:
/// </para>
/// <list type="bullet">
/// <item><c>normalize(v)</c>: <c>dp r.w, v, v</c>, <c>rsq r.w, r.w</c>, <c>mul r, r.w, v</c>.</item>
/// <item><c>length(v)</c>: <c>dp r.w, v, v</c>, <c>sqrt r.w, r.w</c>.</item>
/// <item><c>distance(a, b)</c>: <c>add r, a, -b</c> right before the expansion of <c>length(r)</c>.</item>
/// <item><c>lerp(a, b, t)</c>: <c>add r, -a, b</c>, <c>mad r, t, r, a</c>, or the multiply and add a converter writes for a
/// program that had no multiply-add (SPIR-V), which the compiler contracts to the same multiply-add.</item>
/// <item><c>pow(x, y)</c>: <c>log r, x</c>, <c>mul r, r, y</c>, <c>exp r, r</c>. A constant exponent must not be an integer
/// or end in .5, because the compiler expands those into multiplications, square roots and reciprocals instead.</item>
/// <item><c>reflect(i, n)</c>: <c>dp3 d, i, n</c>, <c>add d, d, d</c>, <c>mad r, n, -d, i</c>, or its last step as a
/// multiply and an add.</item>
/// </list>
/// <para>
/// The intermediate results must be read only by the next instruction of the sequence, the sequence must be in one block
/// and the values it reads must not change before its last instruction, where the call reads them.
/// </para>
/// </remarks>
internal sealed class UsilFunctionIdioms : IUsilOptimizer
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
		bool[] used = new bool[instructions.Count];
		Dictionary<int, HashSet<int>> splits = [];
		bool changed = false;
		for (int i = 0; i < instructions.Count; i++)
		{
			if (used[i] || defUse.IsInCompilerChosenBranch(i))
			{
				continue;
			}
			IdiomMatch? match = MatchNormalizeOrLength(defUse, i, used) ?? MatchLerp(defUse, i) ?? MatchPow(defUse, i) ?? MatchReflect(defUse, i);
			if (match is null || match.Removed.Any(index => used[index]) || (match.Split is { } split && used[split.Index]))
			{
				continue;
			}
			foreach (int index in match.Removed)
			{
				used[index] = true;
				result[index] = null;
			}
			if (match.Split is { } taken)
			{
				if (!splits.TryGetValue(taken.Index, out HashSet<int>? positions))
				{
					positions = [];
					splits.Add(taken.Index, positions);
				}
				positions.UnionWith(taken.Positions);
			}
			result[i] = match.Replacement;
			changed = true;
		}
		foreach ((int index, HashSet<int> positions) in splits)
		{
			result[index] = WithoutLanes(instructions[index], positions);
		}
		if (changed)
		{
			UsilChains.Compact(result, instructions);
		}
		return changed;
	}

	/// <summary>
	/// A matched function: the instructions it removes, the call that replaces its last instruction and, when it takes
	/// only some components of an elementwise instruction, those components.
	/// </summary>
	private sealed record class IdiomMatch(int[] Removed, UsilInstruction Replacement, LaneSplit? Split = null);

	/// <summary>
	/// The components, by position, that a match takes from an elementwise instruction whose other components stay.
	/// </summary>
	private sealed record class LaneSplit(int Index, int[] Positions);

	/// <summary>
	/// An elementwise instruction without the components at <paramref name="positions"/>, or null when none remain.
	/// </summary>
	private static UsilInstruction? WithoutLanes(UsilInstruction instruction, HashSet<int> positions)
	{
		int[] keep = [.. Enumerable.Range(0, instruction.DestOperand!.Mask.Length).Where(p => !positions.Contains(p))];
		if (keep.Length == 0)
		{
			return null;
		}
		instruction.DestOperand.Mask = [.. keep.Select(p => instruction.DestOperand.Mask[p])];
		for (int i = 0; i < instruction.SrcOperands.Count; i++)
		{
			instruction.SrcOperands[i] = SelectPositions(instruction.SrcOperands[i], keep);
		}
		return instruction;
	}

	/// <summary>
	/// The components of an elementwise source at <paramref name="positions"/> of its selection.
	/// </summary>
	private static UsilOperand SelectPositions(UsilOperand operand, int[] positions)
	{
		UsilOperand result = new(operand);
		if (operand.OperandType == UsilOperandType.ImmediateFloat && operand.ImmFloat.Length > 1)
		{
			result.ImmFloat = [.. positions.Select(p => operand.ImmFloat[p])];
			result.Mask = [.. Enumerable.Range(0, positions.Length)];
		}
		else if (operand.OperandType == UsilOperandType.ImmediateInt && operand.ImmInt.Length > 1)
		{
			result.ImmInt = [.. positions.Select(p => operand.ImmInt[p])];
			result.Mask = [.. Enumerable.Range(0, positions.Length)];
		}
		else if (!operand.IsImmediate)
		{
			result.Mask = [.. positions.Select(p => operand.Mask[p])];
		}
		return result;
	}

	/// <summary>
	/// <c>normalize(v)</c>, <c>length(v)</c> or <c>distance(a, b)</c> ending at instruction <paramref name="last"/>.
	/// </summary>
	/// <param name="defUse">The analysis.</param>
	/// <param name="last">The last instruction of the expansion.</param>
	/// <param name="used">The instructions earlier matches removed or replaced, which a distance cannot take its
	/// difference from.</param>
	private static IdiomMatch? MatchNormalizeOrLength(UsilDefUse defUse, int last, bool[] used)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction final = instructions[last];
		if (IsFinal(final, UsilInstructionType.SquareRoot) && final.DestOperand!.Mask.Length == 1)
		{
			// length: sqrt of the dot product of a vector with itself.
			if (FindLink(defUse, last, final.SrcOperands[0], false) is int dot && TryGetSelfDot(defUse, dot) is { } vector)
			{
				if (MatchDistance(defUse, vector, dot, last) is { } distance && !distance.Removed.Any(index => used[index]))
				{
					return distance;
				}
				if (UsilChains.IsPreservedAt(defUse, vector, dot, last, [dot]))
				{
					return new IdiomMatch([dot, last], UsilChains.CreateCall(final, "length", null, [new UsilOperand(vector)]));
				}
			}
			return null;
		}
		if (!IsFinal(final, UsilInstructionType.Multiply))
		{
			return null;
		}
		for (int side = 0; side < 2; side++)
		{
			UsilOperand scale = final.SrcOperands[side];
			UsilOperand value = final.SrcOperands[1 - side];
			if (FindLink(defUse, last, scale, true) is not int rsq || !UsilChains.IsPlainFloatOperation(instructions[rsq], UsilInstructionType.SquareRootReciprocal)
				|| instructions[rsq].DestOperand!.Mask.Length != 1
				|| FindLink(defUse, rsq, instructions[rsq].SrcOperands[0], false) is not int dot || TryGetSelfDot(defUse, dot) is not { } vector
				|| vector.Mask.Length != final.DestOperand!.Mask.Length || !UsilChains.AreSameRead(vector, value)
				|| !UsilChains.IsPreservedAt(defUse, vector, dot, last, [dot, rsq]) || !UsilChains.IsPreservedAt(defUse, value, last, last, [dot, rsq]))
			{
				continue;
			}
			return new IdiomMatch([dot, rsq, last], UsilChains.CreateCall(final, "normalize", null, [new UsilOperand(value)]));
		}
		return null;
	}

	/// <summary>
	/// <c>distance(a, b)</c>: the length at instruction <paramref name="last"/> of the vector <paramref name="vector"/>,
	/// which the dot product at <paramref name="dot"/> reads, when the vector is the difference <c>add d, a, -b</c> of two
	/// registers computed right before the length and read by nothing else.
	/// </summary>
	/// <remarks>
	/// The compiler expands <c>distance(a, b)</c> to exactly <c>add r, a, -b</c>, <c>dp r, r, r</c>, <c>sqrt r, r</c>. The
	/// difference must come right before the length, with only the dot product between, which is where the expression
	/// folder would have written it as <c>length(a - b)</c>: the subtraction stays in its place among the statements.
	/// Constants are left out, because a call broadcasts a constant with equal lanes as a scalar.
	/// </remarks>
	private static IdiomMatch? MatchDistance(UsilDefUse defUse, UsilOperand vector, int dot, int last)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		if (!UsilChains.IsPlainRegisterRead(vector, UsilOperandType.TempRegister) || defUse.GetReachingDefinitions(vector, 0) is not { Count: 1 } definitions)
		{
			return null;
		}
		int difference = definitions.First() / 4;
		UsilInstruction add = instructions[difference];
		if (difference >= dot || !defUse.InSameBlock(difference, last) || !UsilChains.IsPlainFloatOperation(add, UsilInstructionType.Add)
			|| !UsilChains.ReadsResultOf(defUse, vector, difference) || !IsSingleDefinitionUse(defUse, difference, instructions[dot]))
		{
			return null;
		}
		for (int i = difference + 1; i < last; i++)
		{
			if (i != dot)
			{
				return null;
			}
		}
		int[] removed = [difference, dot];
		for (int side = 0; side < 2; side++)
		{
			UsilOperand first = add.SrcOperands[side];
			UsilOperand negated = add.SrcOperands[1 - side];
			if (first.IsImmediate || first.Negative || first.AbsoluteValue || negated.IsImmediate || !negated.Negative || negated.AbsoluteValue
				|| !UsilChains.IsPreservedAt(defUse, first, difference, last, removed) || !UsilChains.IsPreservedAt(defUse, negated, difference, last, removed))
			{
				continue;
			}
			UsilOperand second = new(negated);
			second.Negative = false;
			return new IdiomMatch(removed, UsilChains.CreateCall(instructions[last], "distance", null, [new UsilOperand(first), second]));
		}
		return null;
	}

	/// <summary>
	/// <c>lerp(a, b, t)</c> ending at instruction <paramref name="last"/>: <c>t * (b - a) + a</c> as one multiply-add or as
	/// a multiply and an add.
	/// </summary>
	private static IdiomMatch? MatchLerp(UsilDefUse defUse, int last)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction final = instructions[last];
		if (IsFinal(final, UsilInstructionType.MultiplyAdd))
		{
			UsilOperand start = final.SrcOperands[2];
			for (int side = 0; side < 2; side++)
			{
				if (FindLink(defUse, last, final.SrcOperands[side], false) is int difference
					&& TryGetDifference(defUse, difference, start, last, [difference]) is { } end)
				{
					return new IdiomMatch([difference, last], CreateLerp(final, start, end, final.SrcOperands[1 - side]));
				}
			}
			return null;
		}
		if (!IsFinal(final, UsilInstructionType.Add))
		{
			return null;
		}
		for (int side = 0; side < 2; side++)
		{
			UsilOperand start = final.SrcOperands[1 - side];
			if (FindLink(defUse, last, final.SrcOperands[side], false) is not int product
				|| !UsilChains.IsPlainFloatOperation(instructions[product], UsilInstructionType.Multiply))
			{
				continue;
			}
			UsilInstruction multiply = instructions[product];
			for (int factor = 0; factor < 2; factor++)
			{
				UsilOperand amount = multiply.SrcOperands[1 - factor];
				if (FindLink(defUse, product, multiply.SrcOperands[factor], false) is int difference
					&& TryGetDifference(defUse, difference, start, last, [difference, product]) is { } end
					&& UsilChains.IsPreservedAt(defUse, amount, product, last, [difference, product]))
				{
					return new IdiomMatch([difference, product, last], CreateLerp(final, start, end, amount));
				}
			}
		}
		return null;
	}

	/// <summary>
	/// <c>pow(x, y)</c> ending at instruction <paramref name="last"/>.
	/// </summary>
	private static IdiomMatch? MatchPow(UsilDefUse defUse, int last)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction final = instructions[last];
		if (!IsFinal(final, UsilInstructionType.Exponent2)
			|| FindLink(defUse, last, final.SrcOperands[0], false) is not int product
			|| !UsilChains.IsPlainFloatOperation(instructions[product], UsilInstructionType.Multiply))
		{
			return null;
		}
		UsilInstruction multiply = instructions[product];
		for (int side = 0; side < 2; side++)
		{
			UsilOperand exponent = multiply.SrcOperands[1 - side];
			UsilOperand link = multiply.SrcOperands[side];
			if (!IsExpandedExponent(exponent) || FindLogarithm(defUse, product, link) is not (int logarithm, int[] positions))
			{
				continue;
			}
			UsilInstruction log = instructions[logarithm];
			bool whole = positions.Length == log.DestOperand!.Mask.Length && positions.Select((p, i) => p == i).All(b => b);
			// A logarithm that keeps other components still writes its register, so only a whole one is removed.
			int[] removed = whole ? [logarithm, product] : [product];
			UsilOperand value = whole ? log.SrcOperands[0] : SelectPositions(log.SrcOperands[0], positions);
			if (!UsilChains.IsPreservedAt(defUse, exponent, product, last, removed) || !UsilChains.IsPreservedAt(defUse, log.SrcOperands[0], logarithm, last, removed))
			{
				continue;
			}
			UsilInstruction call = UsilChains.CreateCall(final, "pow", null, [new UsilOperand(value), new UsilOperand(exponent)]);
			return whole
				? new IdiomMatch([logarithm, product, last], call)
				: new IdiomMatch([product, last], call, new LaneSplit(logarithm, positions));
		}
		return null;
	}

	/// <summary>
	/// The logarithm whose components <paramref name="link"/> of instruction <paramref name="index"/> reads, and their
	/// positions in it, when the link is the only reader of those components. The logarithm may compute more components
	/// for other readers: it is elementwise, so the components the link reads can be taken out of it.
	/// </summary>
	private static (int Index, int[] Positions)? FindLogarithm(UsilDefUse defUse, int index, UsilOperand link)
	{
		if (!UsilChains.IsPlainRegisterRead(link, UsilOperandType.TempRegister) || defUse.GetReachingDefinitions(link, 0) is not { Count: 1 } definitions)
		{
			return null;
		}
		int logarithm = definitions.First() / 4;
		UsilInstruction log = defUse.Instructions[logarithm];
		if (logarithm >= index || !defUse.InSameBlock(logarithm, index) || !UsilChains.IsPlainFloatOperation(log, UsilInstructionType.Logarithm2)
			|| log.DestOperand!.RegisterIndex != link.RegisterIndex || link.Mask.Distinct().Count() != link.Mask.Length)
		{
			return null;
		}
		int[] positions = new int[link.Mask.Length];
		for (int lane = 0; lane < link.Mask.Length; lane++)
		{
			int component = link.Mask[lane];
			positions[lane] = Array.IndexOf(log.DestOperand.Mask, component);
			if (positions[lane] < 0 || !defUse.IsOnlyDefinition(link, lane, logarithm, component)
				|| defUse.GetUses(logarithm, component).Any(use => !ReferenceEquals(use.Operand, link) || use.Nested))
			{
				return null;
			}
		}
		return (logarithm, positions);
	}

	/// <summary>
	/// <c>reflect(i, n)</c> ending at instruction <paramref name="last"/>: <c>dp3 d, i, n</c>, <c>add d, d, d</c>,
	/// <c>mad r, n, -d, i</c>, or the multiply and the add of the last step.
	/// </summary>
	private static IdiomMatch? MatchReflect(UsilDefUse defUse, int last)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		UsilInstruction final = instructions[last];
		if (final.DestOperand?.Mask.Length != 3)
		{
			return null;
		}
		if (IsFinal(final, UsilInstructionType.MultiplyAdd))
		{
			return MatchReflect(defUse, last, final.SrcOperands[0], final.SrcOperands[1], final.SrcOperands[2], -1);
		}
		if (!IsFinal(final, UsilInstructionType.Add))
		{
			return null;
		}
		// A multiply and an add, as converters write a program without multiply-adds (SPIR-V).
		for (int side = 0; side < 2; side++)
		{
			if (FindLink(defUse, last, final.SrcOperands[side], false) is int product
				&& UsilChains.IsPlainFloatOperation(instructions[product], UsilInstructionType.Multiply)
				&& MatchReflect(defUse, last, instructions[product].SrcOperands[0], instructions[product].SrcOperands[1], final.SrcOperands[1 - side], product) is { } match)
			{
				return match;
			}
		}
		return null;
	}

	/// <summary>
	/// <c>reflect(i, n)</c> from the factors of <c>n * -(d + d)</c> and the incident vector added to it, where
	/// <paramref name="product"/> is the separate multiply of the factors or -1 when the last instruction multiplies them.
	/// </summary>
	private static IdiomMatch? MatchReflect(UsilDefUse defUse, int last, UsilOperand first, UsilOperand second, UsilOperand incident, int product)
	{
		List<UsilInstruction> instructions = defUse.Instructions;
		int scaleAt = product >= 0 ? product : last;
		for (int side = 0; side < 2; side++)
		{
			UsilOperand scale = side == 0 ? first : second;
			UsilOperand normal = side == 0 ? second : first;
			// The scale is -(d + d): the negated read of the doubled dot product.
			if (!scale.Negative || scale.AbsoluteValue || FindNegatedLink(defUse, scaleAt, scale) is not int doubled)
			{
				continue;
			}
			UsilInstruction add = instructions[doubled];
			int dot = FindLinkOperand(defUse, doubled, add.SrcOperands[0]);
			if (!UsilChains.IsPlainFloatOperation(add, UsilInstructionType.Add) || add.DestOperand!.Mask.Length != 1 || dot < 0
				|| FindLinkOperand(defUse, doubled, add.SrcOperands[1]) != dot || !defUse.InSameBlock(dot, doubled))
			{
				continue;
			}
			UsilInstruction dotProduct = instructions[dot];
			if (!UsilChains.IsPlainFloatOperation(dotProduct, UsilInstructionType.DotProduct3) || dotProduct.DestOperand!.Mask.Length != 1
				|| !IsSingleDefinitionUse(defUse, dot, add))
			{
				continue;
			}
			int[] removed = product >= 0 ? [dot, doubled, product] : [dot, doubled];
			for (int order = 0; order < 2; order++)
			{
				UsilOperand dotIncident = dotProduct.SrcOperands[order];
				UsilOperand dotNormal = dotProduct.SrcOperands[1 - order];
				if (UsilChains.AreSameRead(dotIncident, incident) && UsilChains.AreSameRead(dotNormal, normal)
					&& UsilChains.IsPreservedAt(defUse, dotIncident, dot, last, removed) && UsilChains.IsPreservedAt(defUse, incident, last, last, removed)
					&& UsilChains.IsPreservedAt(defUse, dotNormal, dot, last, removed) && UsilChains.IsPreservedAt(defUse, normal, scaleAt, last, removed))
				{
					return new IdiomMatch([.. removed, last], UsilChains.CreateCall(instructions[last], "reflect", null, [new UsilOperand(incident), new UsilOperand(normal)]));
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The instruction whose scalar result the negated operand <paramref name="scale"/> reads in every lane, when the
	/// operand is its only reader.
	/// </summary>
	private static int? FindNegatedLink(UsilDefUse defUse, int index, UsilOperand scale)
	{
		if (scale.OperandType != UsilOperandType.TempRegister || scale.ArrayRelative is not null || scale.LaneStorage is not null
			|| scale.Mask.Length == 0 || defUse.GetReachingDefinitions(scale, 0) is not { Count: 1 } definitions)
		{
			return null;
		}
		int previous = definitions.First() / 4;
		UsilOperand? dest = defUse.Instructions[previous].DestOperand;
		if (previous >= index || !defUse.InSameBlock(previous, index) || dest is null || dest.Mask.Length != 1 || scale.RegisterIndex != dest.RegisterIndex
			|| !UsilChains.IsOnlyReadBy(defUse, previous, scale))
		{
			return null;
		}
		for (int lane = 0; lane < scale.Mask.Length; lane++)
		{
			if (scale.Mask[lane] != dest.Mask[0] || !defUse.IsOnlyDefinition(scale, lane, previous, dest.Mask[0]))
			{
				return null;
			}
		}
		return previous;
	}

	/// <summary>
	/// The instruction whose scalar result <paramref name="operand"/> reads with no other definition, or -1.
	/// </summary>
	private static int FindLinkOperand(UsilDefUse defUse, int index, UsilOperand operand)
	{
		if (!UsilChains.IsPlainRegisterRead(operand, UsilOperandType.TempRegister) || defUse.GetReachingDefinitions(operand, 0) is not { Count: 1 } definitions)
		{
			return -1;
		}
		int previous = definitions.First() / 4;
		return previous < index && UsilChains.ReadsResultOf(defUse, operand, previous) ? previous : -1;
	}

	/// <summary>
	/// Whether every read of the result of instruction <paramref name="index"/> is an operand of <paramref name="reader"/>.
	/// </summary>
	private static bool IsSingleDefinitionUse(UsilDefUse defUse, int index, UsilInstruction reader)
	{
		bool any = false;
		foreach (UsilUse use in defUse.GetUses(index))
		{
			if (use.Nested || !ReferenceEquals(defUse.Instructions[use.InstructionIndex], reader))
			{
				return false;
			}
			any = true;
		}
		return any;
	}

	private static UsilInstruction CreateLerp(UsilInstruction final, UsilOperand start, UsilOperand end, UsilOperand amount)
	{
		return UsilChains.CreateCall(final, "lerp", null, [new UsilOperand(start), new UsilOperand(end), new UsilOperand(amount)]);
	}

	/// <summary>
	/// Reads instruction <paramref name="index"/> as <c>b - a</c> (an add of <c>b</c> and the negated <paramref name="start"/>),
	/// where <paramref name="start"/> is read at <paramref name="last"/> with the same value.
	/// </summary>
	/// <returns><c>b</c>, or null.</returns>
	private static UsilOperand? TryGetDifference(UsilDefUse defUse, int index, UsilOperand start, int last, int[] removed)
	{
		UsilInstruction add = defUse.Instructions[index];
		if (!UsilChains.IsPlainFloatOperation(add, UsilInstructionType.Add) || add.DestOperand!.Mask.Length != start.GetValueCount()
			|| !UsilChains.IsMovableValue(start) || start.Negative || start.AbsoluteValue || !UsilChains.IsPreservedAt(defUse, start, last, last, removed))
		{
			return null;
		}
		for (int side = 0; side < 2; side++)
		{
			UsilOperand negated = add.SrcOperands[side];
			UsilOperand end = add.SrcOperands[1 - side];
			if (IsNegationOf(negated, start) && UsilChains.IsPreservedAt(defUse, end, index, last, removed)
				&& UsilChains.IsPreservedAt(defUse, negated, index, last, removed))
			{
				return end;
			}
		}
		return null;
	}

	/// <summary>
	/// Whether <paramref name="negated"/> reads the negation of <paramref name="value"/>: the same read with the negation
	/// flag, or an immediate with every lane negated.
	/// </summary>
	private static bool IsNegationOf(UsilOperand negated, UsilOperand value)
	{
		if (value.IsImmediate)
		{
			if (negated.OperandType != UsilOperandType.ImmediateFloat || value.OperandType != UsilOperandType.ImmediateFloat
				|| negated.ImmFloat.Length != value.ImmFloat.Length)
			{
				return false;
			}
			for (int i = 0; i < value.ImmFloat.Length; i++)
			{
				if (BitConverter.SingleToInt32Bits(-value.ImmFloat[i]) != BitConverter.SingleToInt32Bits(negated.ImmFloat[i]))
				{
					return false;
				}
			}
			return true;
		}
		if (!negated.Negative)
		{
			return false;
		}
		UsilOperand positive = new(negated);
		positive.Negative = false;
		return UsilChains.AreSameRead(positive, value);
	}

	/// <summary>
	/// The vector a dot product at <paramref name="index"/> multiplies with itself, when it does.
	/// </summary>
	private static UsilOperand? TryGetSelfDot(UsilDefUse defUse, int index)
	{
		UsilInstruction dot = defUse.Instructions[index];
		int width = dot.InstructionType switch
		{
			UsilInstructionType.DotProduct2 => 2,
			UsilInstructionType.DotProduct3 => 3,
			UsilInstructionType.DotProduct4 => 4,
			_ => 0,
		};
		if (width == 0 || !UsilChains.IsPlainFloatOperation(dot, dot.InstructionType) || dot.DestOperand!.Mask.Length != 1)
		{
			return null;
		}
		UsilOperand vector = dot.SrcOperands[0];
		return vector.Mask.Length == width && !vector.IsImmediate && UsilChains.IsMovableValue(vector) && UsilChains.AreSameRead(vector, dot.SrcOperands[1])
			? vector
			: null;
	}

	/// <summary>
	/// The instruction whose result <paramref name="link"/> of instruction <paramref name="index"/> reads, when the link is
	/// its only reader and both are in one block.
	/// </summary>
	/// <param name="defUse">The analysis.</param>
	/// <param name="index">The reading instruction.</param>
	/// <param name="link">The operand that reads the result.</param>
	/// <param name="scalar">Whether the link reads one component of a scalar result in every lane.</param>
	private static int? FindLink(UsilDefUse defUse, int index, UsilOperand link, bool scalar)
	{
		if (link.OperandType != UsilOperandType.TempRegister || link.Mask.Length == 0
			|| defUse.GetReachingDefinitions(link, 0) is not { Count: 1 } definitions)
		{
			return null;
		}
		int previous = definitions.First() / 4;
		if (previous >= index || !defUse.InSameBlock(previous, index)
			|| !(scalar ? UsilChains.ReadsScalarResultOf(defUse, link, previous) : UsilChains.ReadsResultOf(defUse, link, previous))
			|| !UsilChains.IsOnlyReadBy(defUse, previous, link))
		{
			return null;
		}
		return previous;
	}

	/// <summary>
	/// Whether the last instruction of a function's expansion has <paramref name="type"/>; it may saturate, which the call
	/// keeps.
	/// </summary>
	private static bool IsFinal(UsilInstruction instruction, UsilInstructionType type)
	{
		return UsilChains.IsPlainFloatOperation(instruction, type, false, true);
	}

	/// <summary>
	/// Whether the compiler expands <c>pow(x, y)</c> with this exponent into a logarithm, a multiply and an exponent.
	/// </summary>
	/// <remarks>
	/// Constant exponents that are integers or end in .5 are expanded into multiplications, square roots and reciprocals.
	/// </remarks>
	private static bool IsExpandedExponent(UsilOperand exponent)
	{
		if (exponent.OperandType == UsilOperandType.ImmediateInt)
		{
			return false;
		}
		if (exponent.OperandType != UsilOperandType.ImmediateFloat)
		{
			return true;
		}
		foreach (float value in exponent.ImmFloat)
		{
			if (!float.IsFinite(value) || MathF.Abs(value) > 1E6f || value * 2f == MathF.Round(value * 2f))
			{
				return false;
			}
		}
		return true;
	}
}
