using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// Makes one mistake at a time in a real body: the kinds of mistakes that a generator could make.
/// </summary>
/// <param name="model">The types of the game.</param>
internal sealed class BodyMutator(ManagedModel model)
{
	/// <summary>
	/// The operations that are easily confused with each other.
	/// </summary>
	private static readonly ImmutableArray<ImmutableArray<CilOpCode>> SimilarOperations =
	[
		[CilOpCodes.Add, CilOpCodes.Sub, CilOpCodes.Mul, CilOpCodes.Div, CilOpCodes.Div_Un, CilOpCodes.Rem, CilOpCodes.Rem_Un, CilOpCodes.And, CilOpCodes.Or, CilOpCodes.Xor],
		[CilOpCodes.Shl, CilOpCodes.Shr, CilOpCodes.Shr_Un],
		[CilOpCodes.Neg, CilOpCodes.Not, CilOpCodes.Nop],
		[CilOpCodes.Clt, CilOpCodes.Clt_Un, CilOpCodes.Cgt, CilOpCodes.Cgt_Un, CilOpCodes.Ceq],
		[CilOpCodes.Blt, CilOpCodes.Blt_Un, CilOpCodes.Ble, CilOpCodes.Ble_Un, CilOpCodes.Bgt, CilOpCodes.Bgt_Un, CilOpCodes.Bge, CilOpCodes.Bge_Un, CilOpCodes.Beq, CilOpCodes.Bne_Un],
		[CilOpCodes.Blt_S, CilOpCodes.Blt_Un_S, CilOpCodes.Ble_S, CilOpCodes.Ble_Un_S, CilOpCodes.Bgt_S, CilOpCodes.Bgt_Un_S, CilOpCodes.Bge_S, CilOpCodes.Bge_Un_S, CilOpCodes.Beq_S, CilOpCodes.Bne_Un_S],
		[CilOpCodes.Brtrue, CilOpCodes.Brfalse],
		[CilOpCodes.Brtrue_S, CilOpCodes.Brfalse_S],
		[CilOpCodes.Conv_I1, CilOpCodes.Conv_U1, CilOpCodes.Conv_I2, CilOpCodes.Conv_U2, CilOpCodes.Conv_I4, CilOpCodes.Conv_U4, CilOpCodes.Conv_I8, CilOpCodes.Conv_U8, CilOpCodes.Conv_R4, CilOpCodes.Conv_R8, CilOpCodes.Nop],
		[CilOpCodes.Call, CilOpCodes.Callvirt],
		[CilOpCodes.Castclass, CilOpCodes.Isinst, CilOpCodes.Unbox_Any],
		[CilOpCodes.Ldind_I1, CilOpCodes.Ldind_U1, CilOpCodes.Ldind_I2, CilOpCodes.Ldind_U2, CilOpCodes.Ldind_I4, CilOpCodes.Ldind_U4],
		[CilOpCodes.Ldelem_I1, CilOpCodes.Ldelem_U1, CilOpCodes.Ldelem_I2, CilOpCodes.Ldelem_U2, CilOpCodes.Ldelem_I4, CilOpCodes.Ldelem_U4],
		[CilOpCodes.Throw, CilOpCodes.Pop],
		[CilOpCodes.Volatile, CilOpCodes.Nop],
		[CilOpCodes.Readonly, CilOpCodes.Nop],
	];

	/// <summary>
	/// All mistakes in a body.
	/// </summary>
	public IEnumerable<Mutant> GetAll(MutableBody body)
	{
		return Enumerable.Range(0, body.Steps.Length).SelectMany(i => ChangeStep(body, i))
			.Concat(ChangeOrder(body))
			.Concat(ChangeHandlers(body))
			.Where(m => !m.Body.IsSameAs(body));
	}

	private IEnumerable<Mutant> ChangeStep(MutableBody body, int index)
	{
		MutableStep step = body.Steps[index];
		foreach (CilOpCode other in SimilarOperations.Where(g => g.Contains(step.Code)).SelectMany(g => g).Where(c => c != step.Code))
		{
			yield return Change(step with { Code = other, Operand = other == CilOpCodes.Nop ? null : step.Operand });
		}
		foreach (MutableStep other in ChangeOperand(body, step))
		{
			yield return Change(other);
		}
		CilInstruction instruction = new(step.Code, step.Operand is int or ImmutableArray<int> ? null : step.Operand);
		if (index + 1 < body.Steps.Length)
		{
			yield return body.Replace($"exchange {index}", index, 2, body.Steps[index + 1], step);
		}
		if (instruction.OpCode.Code is CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Castclass)
		{
			yield return body.Replace($"remove {index} {step}", index, 1);
		}

		Mutant Change(MutableStep other)
		{
			return body.Replace($"{index}: {step} -> {other}", index, 1, other);
		}
	}

	private IEnumerable<MutableStep> ChangeOperand(MutableBody body, MutableStep step)
	{
		if (step.IsLocal)
		{
			TypeSignature type = body.Locals[(int)step.Operand!];
			return Enumerable.Range(0, body.Locals.Length).Where(i => i != (int)step.Operand! && body.Locals[i].FullName == type.FullName).Select(i => step with { Operand = i })
				.Concat(step.Code.Code is CilCode.Ldloc_S ? Enumerable.Range(0, body.Method.ArgumentTypes.Length).Where(i => body.Method.ArgumentTypes[i].Signature.FullName == type.FullName).Select(i => new MutableStep(CilOpCodes.Ldarg_S, i)) : []);
		}
		if (step.IsArgument)
		{
			ImmutableArray<ManagedType> types = body.Method.ArgumentTypes;
			return Enumerable.Range(0, types.Length).Where(i => i != (int)step.Operand! && types[i] == types[(int)step.Operand!]).Select(i => step with { Operand = i });
		}
		if (step.IsBranch)
		{
			// Everywhere where a branch or a block with handlers already leads, and one instruction further.
			return body.Steps.SelectMany(s => s.Targets).Concat(body.Handlers.SelectMany(h => new[] { h.Start, h.HandlerEnd })).SelectMany(t => new[] { t, t + 1 }).Append(body.Steps.Length - 1).Distinct()
				.Where(t => t != (int)step.Operand! && t < body.Steps.Length).Select(t => step with { Operand = t });
		}
		if (step.IsSwitch)
		{
			ImmutableArray<int> targets = step.Targets;
			return Enumerable.Range(0, targets.Length - 1).Where(i => targets[i] != targets[i + 1]).Select(i => step with { Operand = targets.SetItem(i, targets[i + 1]).SetItem(i + 1, targets[i]) })
				.Append(step with { Operand = targets.RemoveAt(targets.Length - 1) })
				.Append(step with { Operand = targets.Add(targets[^1]) });
		}
		CilInstruction instruction = new(step.Code, step.Operand);
		if (instruction.IsLdcI4())
		{
			int value = instruction.GetLdcI4Constant();
			return new[] { unchecked(value + 1), unchecked(value - 1), ~value, unchecked(-value), value ^ int.MinValue, value ^ 0x80, value ^ 0x8000, unchecked(value + 256), unchecked(value + 32) }
				.Where(v => v != value).Distinct().Select(v => new MutableStep(CilOpCodes.Ldc_I4, v));
		}
		return step.Operand switch
		{
			long number => new[] { unchecked(number + 1), unchecked(number - 1), ~number, unchecked(-number), number ^ (1L << 32), number ^ long.MinValue }.Where(v => v != number).Distinct().Select(v => step with { Operand = v }),
			float number => new[] { -number, MathF.BitIncrement(number), MathF.BitDecrement(number), float.NaN, float.PositiveInfinity, 0f, -0f }.Where(v => BitConverter.SingleToInt32Bits(v) != BitConverter.SingleToInt32Bits(number)).Select(v => step with { Operand = v }),
			double number => new[] { -number, Math.BitIncrement(number), Math.BitDecrement(number), (float)number, double.NaN, double.PositiveInfinity, 0d, -0d }.Where(v => BitConverter.DoubleToInt64Bits(v) != BitConverter.DoubleToInt64Bits(number)).Select(v => step with { Operand = v }),
			string text => [step with { Operand = text + " " }, step with { Operand = "" }],
			FieldDefinition field => field.DeclaringType!.Fields.Where(f => f != field && f.IsStatic == field.IsStatic && f.Signature!.FieldType.FullName == field.Signature!.FieldType.FullName).Take(4).Select(f => step with { Operand = f }),
			MethodDefinition method => method.DeclaringType!.Methods.Where(m => m != method && m.IsStatic == method.IsStatic && !(m.IsConstructor && m.IsStatic) && HaveSameSignature(m, method)).Take(4).Select(m => step with { Operand = m }),
			TypeDefinition type => FindSimilarTypes(type).Select(t => step with { Operand = t }),
			_ => [],
		};
	}

	private static bool HaveSameSignature(MethodDefinition a, MethodDefinition b)
	{
		return a.IsConstructor == b.IsConstructor
			&& a.Signature!.ReturnType.FullName == b.Signature!.ReturnType.FullName
			&& a.GenericParameters.Count == b.GenericParameters.Count
			&& a.Signature.ParameterTypes.Select(t => t.FullName).SequenceEqual(b.Signature.ParameterTypes.Select(t => t.FullName));
	}

	/// <summary>
	/// The base class, a derived class and the classes beside it, or the numbers with the same size.
	/// </summary>
	private IEnumerable<TypeDefinition> FindSimilarTypes(TypeDefinition type)
	{
		if (type.IsValueType)
		{
			string[] names = type.Name?.Value switch
			{
				"Int32" => ["UInt32", "Single", "Int16"],
				"UInt32" => ["Int32"],
				"Byte" => ["SByte", "Boolean"],
				"Int16" => ["UInt16", "Char"],
				"Int64" => ["UInt64", "Double"],
				"Single" => ["Double", "Int32"],
				_ => [],
			};
			return type.DeclaringModule!.TopLevelTypes.Where(t => t.Namespace == "System" && names.Contains(t.Name?.Value));
		}
		IEnumerable<TypeDefinition> above = type.BaseType is TypeDefinition parent ? [parent] : [];
		return above.Concat(type.DeclaringModule!.GetAllTypes().Where(t => t != type && t.GenericParameters.Count == 0 && (t.BaseType == type || (t.BaseType == type.BaseType && type.BaseType != model.ObjectType.Definition))).Take(3));
	}

	/// <summary>
	/// Exchanges, removes and repeats whole statements and expressions.
	/// </summary>
	private static IEnumerable<Mutant> ChangeOrder(MutableBody body)
	{
		if (body.Write() is not { } written)
		{
			yield break;
		}
		int[]? depths = FindDepths(body, written);
		if (depths is null)
		{
			yield break;
		}
		HashSet<int> targets = [.. body.Steps.SelectMany(s => s.Targets), .. body.Handlers.SelectMany(h => new[] { h.Start, h.End, h.HandlerStart, h.HandlerEnd })];
		List<(int Start, int End)> statements = [];
		int start = -1;
		for (int i = 0; i < body.Steps.Length; i++)
		{
			if (depths[i] == 0)
			{
				start = i;
			}
			else if (start >= 0 && targets.Contains(i))
			{
				start = -1;
			}
			bool isEnd = i + 1 < body.Steps.Length && depths[i + 1] == 0;
			if (start >= 0 && isEnd && body.Steps[i].Code.FlowControl is CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Meta && body.Steps[i].Code != CilOpCodes.Nop)
			{
				statements.Add((start, i + 1));
			}
			if (body.Steps[i].Code.FlowControl is not (CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Meta))
			{
				start = -1;
			}
		}
		for (int i = 0; i < statements.Count; i++)
		{
			(int first, int end) = statements[i];
			ImmutableArray<MutableStep> steps = body.Steps[first..end];
			yield return body.Replace($"remove statement {first}-{end}", first, end - first);
			yield return body.Replace($"repeat statement {first}-{end}", end, 0, steps.AsSpan());
			for (int j = i + 1; j < statements.Count && j <= i + 3 && statements[j].Start == statements[j - 1].End && !targets.Contains(statements[j].Start); j++)
			{
				yield return body.Replace($"move statement {first}-{end} behind {statements[j].End}", first, statements[j].End - first, [.. body.Steps[end..statements[j].End], .. steps]);
			}
		}
		// The two operands of an operation.
		for (int i = 2; i < body.Steps.Length; i++)
		{
			if (written.Instructions[i].GetStackPopCount(written) != 2 || depths[i] < 2 || body.Steps[i].Code.FlowControl is CilFlowControl.Branch or CilFlowControl.Return)
			{
				continue;
			}
			int second = FindStart(i, depths[i] - 1);
			int first = second < 0 ? -1 : FindStart(second, depths[i] - 2);
			if (first >= 0)
			{
				yield return body.Replace($"exchange operands {first}-{second}-{i}", first, i - first, [.. body.Steps[second..i], .. body.Steps[first..second]]);
			}
		}

		// The first instruction of the expression that ends before another one and leaves one value on so many others.
		int FindStart(int end, int depth)
		{
			for (int i = end - 1; i >= 0; i--)
			{
				if (targets.Contains(i + 1) || body.Steps[i].Code.FlowControl is not (CilFlowControl.Next or CilFlowControl.Call or CilFlowControl.Meta) || depths[i] < depth)
				{
					return -1;
				}
				if (depths[i] == depth)
				{
					return i;
				}
			}
			return -1;
		}
	}

	/// <summary>
	/// The number of values on the stack before each instruction, or null if that is not clear.
	/// </summary>
	private static int[]? FindDepths(MutableBody body, CilMethodBody written)
	{
		int[] depths = new int[body.Steps.Length];
		Array.Fill(depths, -1);
		Stack<(int Index, int Depth)> open = new([(0, 0)]);
		foreach (MutableHandler handler in body.Handlers)
		{
			open.Push((handler.HandlerStart, handler.Kind is CilExceptionHandlerType.Exception ? 1 : 0));
		}
		while (open.TryPop(out (int Index, int Depth) current))
		{
			(int i, int depth) = current;
			while (i < depths.Length && depths[i] < 0)
			{
				depths[i] = depth;
				CilInstruction instruction = written.Instructions[i];
				CilFlowControl flow = instruction.OpCode.FlowControl;
				if (flow is CilFlowControl.Return or CilFlowControl.Throw)
				{
					break;
				}
				bool isLeave = instruction.OpCode.Code is CilCode.Leave or CilCode.Leave_S;
				int popped = instruction.GetStackPopCount(written);
				depth = popped < 0 || isLeave ? 0 : depth - popped + instruction.GetStackPushCount();
				if (depth < 0)
				{
					return null;
				}
				foreach (int target in body.Steps[i].Targets)
				{
					open.Push((target, depth));
				}
				if (flow is CilFlowControl.Branch)
				{
					break;
				}
				i++;
			}
		}
		return depths;
	}

	private IEnumerable<Mutant> ChangeHandlers(MutableBody body)
	{
		for (int i = 0; i < body.Handlers.Length; i++)
		{
			MutableHandler handler = body.Handlers[i];
			foreach (int step in new[] { -3, -2, -1, 1, 2, 3 })
			{
				yield return Change($"start {step}", handler with { Start = handler.Start + step });
				yield return Change($"end {step}", handler with { End = handler.End + step });
				yield return Change($"end and handler {step}", handler with { End = handler.End + step, HandlerStart = handler.HandlerStart + step });
				yield return Change($"end of handler {step}", handler with { HandlerEnd = handler.HandlerEnd + step });
			}
			if (handler.Type is TypeDefinition type)
			{
				foreach (TypeDefinition other in FindSimilarTypes(type).Append(model.ObjectType.Definition!).Append(model.ExceptionType.Definition!).Where(t => t != type).Distinct())
				{
					yield return Change($"type {other}", handler with { Type = other });
				}
			}
			else
			{
				yield return Change("fault", handler with { Kind = CilExceptionHandlerType.Fault });
			}
			yield return new Mutant($"handler {i}: removed", body with { Handlers = body.Handlers.RemoveAt(i) }, n => n);
			for (int j = i + 1; j < body.Handlers.Length; j++)
			{
				yield return new Mutant($"handler {i}: after {j}", body with { Handlers = body.Handlers.SetItem(i, body.Handlers[j]).SetItem(j, handler) }, n => n);
			}

			Mutant Change(string description, MutableHandler changed)
			{
				return new Mutant($"handler {i}: {description}", body with { Handlers = body.Handlers.SetItem(i, changed) }, n => n);
			}
		}
	}
}
