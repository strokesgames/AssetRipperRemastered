using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Reads IL without branches as terms and effects, to compare a generated body with the method it was generated from.
/// </summary>
/// <remarks>
/// It is written for these tests from the meaning of the IL instructions and shares nothing with the code that writes them. It can
/// also read the IL of a compiled assembly, which gives real methods to generate again.
/// </remarks>
internal sealed class StraightLineEvaluator
{
	private readonly ManagedModel model;
	private readonly ManagedMethod method;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private readonly Stack<Slot> stack = new();
	private readonly Dictionary<int, Slot> locals = [];

	private StraightLineEvaluator(ManagedModel model, ManagedMethod method, TermFactory terms)
	{
		this.model = model;
		this.method = method;
		this.terms = terms;
		recorder = new EffectRecorder(terms, 0, EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method));
	}

	/// <summary>
	/// Reads a body as the meaning of its method.
	/// </summary>
	/// <param name="model">The model that the operands resolve in.</param>
	/// <param name="method">The method.</param>
	/// <param name="body">Its body.</param>
	/// <param name="terms">The factory to use.</param>
	/// <param name="emptyCalls">The indices of calls that do nothing.</param>
	/// <exception cref="NotSupportedException">The body has a branch or an instruction that is not read here.</exception>
	public static LiftedMethod Read(ManagedModel model, ManagedMethod method, CilMethodBody body, TermFactory terms, ImmutableArray<int> emptyCalls)
	{
		StraightLineEvaluator evaluator = new(model, method, terms);
		Term? result = evaluator.Run(body, emptyCalls);
		LiftedBlock block = new(0, 0, [], EntryFacts.GetNonNull(method, terms), EntryFacts.GetInitializedClasses(method), [.. evaluator.recorder.Effects], BlockExit.Return(result));
		return new LiftedMethod(method, terms, [], [block]);
	}

	/// <summary>
	/// Describes the first difference between what two bodies of one factory do, or returns null.
	/// </summary>
	public static string? FindDifference(LiftedMethod expected, LiftedMethod actual)
	{
		ImmutableArray<Effect> expectedEffects = expected.Blocks[0].Effects;
		ImmutableArray<Effect> actualEffects = actual.Blocks[0].Effects;
		for (int i = 0; i < int.Max(expectedEffects.Length, actualEffects.Length); i++)
		{
			if (i >= expectedEffects.Length || i >= actualEffects.Length || !expectedEffects[i].IsSameAs(actualEffects[i]))
			{
				return $"effect {i} is {(i < actualEffects.Length ? actualEffects[i] : "missing")} instead of {(i < expectedEffects.Length ? expectedEffects[i] : "nothing")}";
			}
		}
		return expected.Blocks[0].Exit.Value == actual.Blocks[0].Exit.Value
			? null
			: $"returns {actual.Blocks[0].Exit.Value} instead of {expected.Blocks[0].Exit.Value}";
	}

	private Term? Run(CilMethodBody body, ImmutableArray<int> emptyCalls)
	{
		if (body.ExceptionHandlers.Count > 0)
		{
			throw new NotSupportedException("exception handler");
		}
		for (int i = 0; i < body.Instructions.Count; i++)
		{
			CilInstruction instruction = body.Instructions[i];
			if (instruction.OpCode.Code is CilCode.Ret)
			{
				Term? result = method.ReturnType.Kind is ManagedTypeKind.Void ? null : Pop(method.ReturnType);
				return stack.Count == 0 && i == body.Instructions.Count - 1 ? result : throw new NotSupportedException("code or values behind the return");
			}
			if (emptyCalls.Contains(i))
			{
				stack.Pop();
			}
			else
			{
				Step(i, instruction, body);
			}
		}
		throw new NotSupportedException("no return");
	}

	private void Step(int index, CilInstruction instruction, CilMethodBody body)
	{
		if (instruction.IsLdarg())
		{
			int argument = instruction.OpCode.Code switch
			{
				CilCode.Ldarg_0 => 0,
				CilCode.Ldarg_1 => 1,
				CilCode.Ldarg_2 => 2,
				CilCode.Ldarg_3 => 3,
				_ => ((Parameter)instruction.Operand!).MethodSignatureIndex,
			};
			Push(terms.Argument(argument, method.ArgumentTypes[argument]), method.ArgumentTypes[argument]);
			return;
		}
		if (instruction.IsLdloc())
		{
			stack.Push(locals.TryGetValue(instruction.GetLocalVariable(body.LocalVariables).Index, out Slot value) ? value : throw new NotSupportedException("local without a value"));
			return;
		}
		if (instruction.IsStloc())
		{
			CilLocalVariable local = instruction.GetLocalVariable(body.LocalVariables);
			ManagedType type = model.GetManagedType(local.VariableType, method);
			Push(Pop(type), type);
			locals[local.Index] = stack.Pop();
			return;
		}
		if (instruction.IsLdcI4())
		{
			Push(terms.SignedConstant(instruction.GetLdcI4Constant(), 32));
			return;
		}
		switch (instruction.OpCode.Code)
		{
			case CilCode.Nop:
				break;
			case CilCode.Dup:
				stack.Push(stack.Peek());
				break;
			case CilCode.Pop:
				stack.Pop();
				break;
			case CilCode.Ldnull:
				Push(terms.Null());
				break;
			case CilCode.Ldstr:
				Push(terms.StringLiteral((string)instruction.Operand!));
				break;
			case CilCode.Ldc_I8:
				Push(terms.SignedConstant((long)instruction.Operand!, 64));
				break;
			case CilCode.Ldc_R4:
				PushFloat(terms.Constant(NumberConstants.GetNativeBits((float)instruction.Operand!), 32));
				break;
			case CilCode.Ldc_R8:
				PushFloat(terms.Constant(NumberConstants.GetNativeBits((double)instruction.Operand!), 64));
				break;
			case CilCode.Ldfld or CilCode.Ldsfld:
				ManagedField loaded = GetField(instruction);
				Push(recorder.Load(GetAddress(index, loaded, loaded.IsStatic ? null : stack.Pop().Value), loaded.Type), loaded.Type);
				break;
			case CilCode.Ldflda or CilCode.Ldsflda:
				ManagedField addressed = GetField(instruction);
				Push(GetAddress(index, addressed, addressed.IsStatic ? null : stack.Pop().Value));
				break;
			case CilCode.Stfld or CilCode.Stsfld:
				ManagedField stored = GetField(instruction);
				Term value = Pop(stored.Type);
				recorder.Store(index, GetAddress(index, stored, stored.IsStatic ? null : stack.Pop().Value), stored.Type, value);
				break;
			case (>= CilCode.Ldind_I1 and <= CilCode.Ldind_Ref) or CilCode.Ldobj:
				Term source = stack.Pop().Value;
				ManagedType sourceType = GetTarget(instruction.OpCode.Code, source);
				Push(recorder.Load(source, sourceType), sourceType);
				break;
			case (>= CilCode.Stind_Ref and <= CilCode.Stind_R8) or CilCode.Stind_I or CilCode.Stobj:
				Slot written = stack.Pop();
				Term destination = stack.Pop().Value;
				ManagedType destinationType = GetTarget(instruction.OpCode.Code, destination);
				stack.Push(written);
				recorder.Store(index, destination, destinationType, Pop(destinationType));
				break;
			case CilCode.Call or CilCode.Callvirt:
				Call(index, instruction);
				break;
			case CilCode.Ldftn:
				Push(terms.MethodHandle(model.GetManagedMethod((IMethodDescriptor)instruction.Operand!, method)));
				break;
			case CilCode.Newobj:
				Create(index, GetMethod(instruction));
				break;
			default:
				Compute(instruction.OpCode.Code);
				break;
		}
	}

	private ManagedField GetField(CilInstruction instruction)
	{
		ManagedField field = model.GetManagedField((IFieldDescriptor)instruction.Operand!, method);
		if (instruction.OpCode.Code is not (CilCode.Ldflda or CilCode.Ldsflda))
		{
			CheckType(field.Type);
		}
		return field;
	}

	/// <summary>
	/// The type of the location behind a by-reference, for which the compilers choose exactly one instruction.
	/// </summary>
	private ManagedType GetTarget(CilCode code, Term address)
	{
		if (StaticTypes.Find(model, address) is not { Kind: ManagedTypeKind.ByReference, ElementType: { } type })
		{
			throw new NotSupportedException("no by-reference");
		}
		string name = type.Kind switch
		{
			ManagedTypeKind.Reference => "Ref",
			ManagedTypeKind.Float => $"R{type.Width / 8}",
			_ when type.Definition?.Name?.Value is "IntPtr" or "UIntPtr" => "I",
			_ => $"{(type.IsSigned || type.Width == 64 || code >= CilCode.Stind_Ref ? "I" : "U")}{type.Width / 8}",
		};
		return code.ToString().EndsWith($"ind_{name}", StringComparison.Ordinal) ? type : throw new NotSupportedException($"{code} of {type}");
	}

	private ManagedMethod GetMethod(CilInstruction instruction)
	{
		ManagedMethod callee = model.GetManagedMethod((IMethodDescriptor)instruction.Operand!, method);
		foreach (ManagedType type in callee.ArgumentTypes.Add(callee.ReturnType).Where(t => t.Kind is not ManagedTypeKind.Void))
		{
			CheckType(type);
		}
		return callee;
	}

	private Term GetAddress(int index, ManagedField field, Term? container)
	{
		if (container is null)
		{
			Initialize(index, field.Owner);
		}
		else if (field.Owner.Kind is ManagedTypeKind.Reference)
		{
			CheckNotNull(index, container);
		}
		return terms.FieldAddress(container, field);
	}

	private void Initialize(int index, ManagedType type)
	{
		// A static constructor does not run itself again, and Unity runs some before all other code.
		bool isRunning = method.Owner == type && method.Definition is { IsStatic: true, IsConstructor: true };
		if (type.HasStaticConstructor && !isRunning && !type.Definition!.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "Il2CppEagerStaticClassConstructionAttribute"))
		{
			recorder.InitializeClass(index, type);
		}
	}

	private void CheckNotNull(int index, Term reference)
	{
		if (reference.Kind is not TermKind.StringLiteral)
		{
			recorder.CheckNotNull(index, reference);
		}
	}

	private void Call(int index, CilInstruction instruction)
	{
		ManagedMethod callee = GetMethod(instruction);
		ImmutableArray<Term> arguments = PopArguments(callee.ArgumentTypes);
		bool isVirtual = instruction.OpCode.Code is CilCode.Callvirt
			&& callee.Definition is { IsVirtual: true, IsFinal: false }
			&& callee.Owner.Definition is { IsSealed: false };
		if (callee.IsStatic || callee.IsInstanceConstructor || callee.Owner.Kind is not ManagedTypeKind.Reference)
		{
			Initialize(index, callee.Owner);
		}
		if (callee.Owner.Kind is ManagedTypeKind.Reference && callee.HasThis)
		{
			// IL2CPP checks the object for "call" as well.
			CheckNotNull(index, arguments[0]);
		}
		Term? result = isVirtual ? recorder.VirtualCall(index, callee, arguments)
			: NumberMethods.Find(callee) is { } function ? terms.FloatFunction(function, arguments)
			: recorder.Call(index, callee, arguments);
		if (result is not null)
		{
			Push(result, callee.ReturnType);
		}
	}

	private void Create(int index, ManagedMethod constructor)
	{
		if (constructor.Owner.Kind is not ManagedTypeKind.Reference)
		{
			throw new NotSupportedException("structure");
		}
		ImmutableArray<Term> arguments = PopArguments(constructor.ArgumentTypes.RemoveAt(0));
		Term created = recorder.Allocate(index, constructor.Owner);
		recorder.Call(index, constructor, arguments.Insert(0, created));
		Push(created);
	}

	private ImmutableArray<Term> PopArguments(ImmutableArray<ManagedType> types)
	{
		Term[] arguments = new Term[types.Length];
		for (int i = types.Length - 1; i >= 0; i--)
		{
			arguments[i] = Pop(types[i]);
		}
		return [.. arguments];
	}

	private void Compute(CilCode code)
	{
		if (!stack.TryPop(out Slot slot))
		{
			throw new NotSupportedException(code.ToString());
		}
		Term b = slot.Value;
		switch (code)
		{
			case CilCode.Neg when slot.IsFloat:
				PushFloat(terms.Xor(b, terms.Constant(TermFactory.SignBit(b.Width), b.Width)));
				return;
			case CilCode.Neg:
				Push(terms.Negate(b));
				return;
			case CilCode.Not:
				Push(terms.Complement(b));
				return;
			case CilCode.Conv_I4 or CilCode.Conv_I8 when slot.IsFloat:
				Push(terms.ConvertFloatToSigned(b, code is CilCode.Conv_I4 ? 32 : 64));
				return;
			case CilCode.Conv_U4 when slot.IsFloat:
				Push(terms.Truncate(terms.ConvertFloatToSigned(b, 64), 32));
				return;
			case CilCode.Conv_I1 or CilCode.Conv_I2 when slot.IsFloat:
				Push(terms.SignExtend(terms.Truncate(terms.ConvertFloatToSigned(b, 32), code is CilCode.Conv_I1 ? 8 : 16), 32));
				return;
			case CilCode.Conv_U1 or CilCode.Conv_U2 when slot.IsFloat:
				Push(terms.ZeroExtend(terms.Truncate(terms.ConvertFloatToSigned(b, 32), code is CilCode.Conv_U1 ? 8 : 16), 32));
				return;
			case CilCode.Conv_R4 or CilCode.Conv_R8:
				int width = code is CilCode.Conv_R4 ? 32 : 64;
				PushFloat(slot.IsFloat ? terms.ConvertFloat(b, width) : terms.ConvertIntegerToFloat(true, b, width));
				return;
			case CilCode.Conv_R_Un when !slot.IsFloat:
				PushFloat(terms.ConvertIntegerToFloat(false, b, 64));
				return;
			case CilCode.Conv_I1 or CilCode.Conv_I2 or CilCode.Conv_I4 when !slot.IsFloat:
				Push(terms.SignExtend(terms.Truncate(b, code switch { CilCode.Conv_I1 => 8, CilCode.Conv_I2 => 16, _ => 32 }), 32));
				return;
			case CilCode.Conv_U1 or CilCode.Conv_U2 or CilCode.Conv_U4 when !slot.IsFloat:
				Push(terms.ZeroExtend(terms.Truncate(b, code switch { CilCode.Conv_U1 => 8, CilCode.Conv_U2 => 16, _ => 32 }), 32));
				return;
			case CilCode.Conv_I8 or CilCode.Conv_I when !slot.IsFloat:
				Push(terms.SignExtend(b, 64));
				return;
			case CilCode.Conv_U8 or CilCode.Conv_U when !slot.IsFloat:
				Push(terms.ZeroExtend(b, 64));
				return;
		}
		Compute(code, stack.TryPop(out Slot first) ? first : throw new NotSupportedException(code.ToString()), slot);
	}

	private void Compute(CilCode code, Slot first, Slot second)
	{
		Term a = first.Value;
		Term b = second.Value;
		if (first.IsFloat != second.IsFloat)
		{
			throw new NotSupportedException(code.ToString());
		}
		if (first.IsFloat)
		{
			ComputeFloat(code, a, b);
			return;
		}
		if (code is CilCode.Shl or CilCode.Shr or CilCode.Shr_Un)
		{
			if (TermFacts.GetUnsignedRange(b).Maximum >= (UInt128)a.Width)
			{
				throw new NotSupportedException("shift by an unknown count");
			}
			Push(code switch
			{
				CilCode.Shl => terms.ShiftLeft(a, b),
				CilCode.Shr => terms.ShiftRightSigned(a, b),
				_ => terms.ShiftRight(a, b),
			});
			return;
		}
		if (a.Width != b.Width)
		{
			throw new NotSupportedException("native integers");
		}
		Push(code switch
		{
			CilCode.Add => terms.Add(a, b),
			CilCode.Sub => terms.Subtract(a, b),
			CilCode.Mul => terms.Multiply(a, b),
			CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un => Divide(code, a, b),
			CilCode.And => terms.And(a, b),
			CilCode.Or => terms.Or(a, b),
			CilCode.Xor => terms.Xor(a, b),
			CilCode.Ceq => terms.ZeroExtend(terms.Equal(a, b), 32),
			CilCode.Cgt => terms.ZeroExtend(terms.Less(true, b, a), 32),
			CilCode.Clt => terms.ZeroExtend(terms.Less(true, a, b), 32),
			// "Not null" is written as an unsigned comparison.
			CilCode.Cgt_Un => terms.ZeroExtend(b.IsZero ? terms.Not(terms.Equal(a, b)) : terms.Less(false, b, a), 32),
			CilCode.Clt_Un => terms.ZeroExtend(terms.Less(false, a, b), 32),
			_ => throw new NotSupportedException(code.ToString()),
		});
	}

	private void ComputeFloat(CilCode code, Term a, Term b)
	{
		TermKind? operation = code switch
		{
			CilCode.Add => TermKind.FloatAdd,
			CilCode.Sub => TermKind.FloatSubtract,
			CilCode.Mul => TermKind.FloatMultiply,
			CilCode.Div => TermKind.FloatDivide,
			CilCode.Rem => TermKind.FloatRemainder,
			_ => null,
		};
		if (a.Width != b.Width)
		{
			throw new NotSupportedException("implicit conversion");
		}
		if (operation is { } kind)
		{
			PushFloat(terms.FloatOperation(kind, a, b));
			return;
		}
		Push(terms.ZeroExtend(code switch
		{
			CilCode.Ceq => terms.FloatCompare(TermKind.FloatEqual, a, b),
			CilCode.Cgt => terms.FloatCompare(TermKind.FloatGreater, a, b),
			CilCode.Clt => terms.FloatCompare(TermKind.FloatGreater, b, a),
			CilCode.Cgt_Un => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, b, a)),
			CilCode.Clt_Un => terms.Not(terms.FloatCompare(TermKind.FloatGreaterOrEqual, a, b)),
			_ => throw new NotSupportedException(code.ToString()),
		}, 32));
	}

	private Term Divide(CilCode code, Term a, Term b)
	{
		bool isSigned = code is CilCode.Div or CilCode.Rem;
		recorder.ThrowIf(0, terms.IsZero(b), RuntimeException.DivideByZero);
		if (isSigned)
		{
			Term isSmallest = terms.Equal(a, terms.Constant(TermFactory.SignBit(a.Width), a.Width));
			recorder.ThrowIf(0, terms.And(isSmallest, terms.Equal(b, terms.SignedConstant(-1, b.Width))), RuntimeException.Overflow);
		}
		return code is CilCode.Div or CilCode.Div_Un ? terms.Divide(isSigned, a, b) : terms.Remainder(isSigned, a, b);
	}

	/// <summary>
	/// Takes a value for a location of a type, which may be narrower than the slot.
	/// </summary>
	private Term Pop(ManagedType type)
	{
		CheckType(type);
		Slot slot = stack.Pop();
		if (slot.IsFloat != type.Kind is ManagedTypeKind.Float || slot.Value.Width < type.Width || (type.Kind is ManagedTypeKind.Float && slot.Value.Width != type.Width))
		{
			throw new NotSupportedException($"{slot.Value} as {type}");
		}
		Term value = terms.Truncate(slot.Value, type.Width);
		// The compilers never make another Boolean than 0 and 1, and terms rely on it.
		return !type.IsBoolean || TermFacts.GetUnsignedWidth(value) == 1 ? value : throw new NotSupportedException("number as a Boolean");
	}

	/// <summary>
	/// Puts a value from a location of a type on the stack, where it has at least 32 bits.
	/// </summary>
	private void Push(Term value, ManagedType type)
	{
		CheckType(type);
		if (type.Kind is ManagedTypeKind.Float)
		{
			PushFloat(value);
		}
		else
		{
			Push(value.Width >= 32 ? value : type.IsSigned ? terms.SignExtend(value, 32) : terms.ZeroExtend(value, 32));
		}
	}

	private static void CheckType(ManagedType type)
	{
		if (type.Width == 0)
		{
			throw new NotSupportedException("structure");
		}
	}

	private void Push(Term value)
	{
		stack.Push(new Slot(value, false));
	}

	private void PushFloat(Term value)
	{
		stack.Push(new Slot(value, true));
	}

	/// <summary>
	/// A value on the evaluation stack.
	/// </summary>
	/// <param name="Value">The value.</param>
	/// <param name="IsFloat">Whether it is a floating-point number.</param>
	private readonly record struct Slot(Term Value, bool IsFloat);
}
