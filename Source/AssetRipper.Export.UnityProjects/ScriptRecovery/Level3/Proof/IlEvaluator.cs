using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Evaluates IL to terms and effects, along one path at a time.
/// </summary>
/// <remarks>
/// <para>
/// The checker and the comparison with original IL use the same evaluator. It knows nothing about the generator, and gives an
/// instruction either its exact meaning in IL2CPP or an <see cref="IlEvaluationException"/>.
/// </para>
/// <para>
/// Effects, results and memory come from an <see cref="EffectRecorder"/>, as on the machine code side, so doing the same things in
/// the same order gives the same terms.
/// </para>
/// </remarks>
internal sealed class IlEvaluator
{
	/// <summary>
	/// No method has that many variables, so the numbers behind it are free for locals that the machine code does not have in memory.
	/// </summary>
	internal const int PrivateVariableStart = 0x100000;

	private readonly IlContext context;
	private readonly IIlDecisions decisions;
	private readonly IReadOnlySet<int> emptyCalls;
	private readonly IlFieldOperations fields;
	private readonly IlArrayOperations arrays;
	private readonly IlTypeOperations types;
	private readonly IlCalls calls;
	private readonly IlHandlerControl handlers;
	private readonly IIlExpansion? expansion;
	private int steps;
	private bool hasBranched;

	/// <summary>
	/// Creates an evaluator for one path.
	/// </summary>
	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="decisions">Chooses the way at each branch.</param>
	/// <param name="emptyCalls">The indices of the calls that the machine code does not have.</param>
	/// <param name="expansion">The methods whose code replaces a call, or null if a call is always a call.</param>
	public IlEvaluator(IlContext context, IIlDecisions decisions, IReadOnlySet<int> emptyCalls, IIlExpansion? expansion = null)
	{
		this.context = context;
		this.decisions = decisions;
		this.emptyCalls = emptyCalls;
		this.expansion = expansion;
		handlers = new IlHandlerControl(context, decisions);
		fields = new IlFieldOperations(context);
		arrays = new IlArrayOperations(context);
		types = new IlTypeOperations(context);
		calls = new IlCalls(context, expansion, state => Run(state, new HashSet<int>()));
	}

	/// <summary>
	/// Evaluates instructions until the method ends or a cut point is reached.
	/// </summary>
	/// <param name="state">The state to start with. Afterwards it is the state at the exit.</param>
	/// <param name="cutPoints">The indices of the instructions at which evaluation stops, unless it starts there.</param>
	/// <param name="visited">Gets the index of every instruction that is evaluated, or null.</param>
	/// <exception cref="IlEvaluationException">The IL is not valid or not understood.</exception>
	/// <exception cref="StubException">A limit is exceeded, or a member is not known.</exception>
	public IlExit Run(IlState state, IReadOnlySet<int> cutPoints, ISet<int>? visited = null)
	{
		bool isStart = true;
		while (true)
		{
			int index = state.Next;
			if (!isStart && cutPoints.Contains(index))
			{
				return new IlExit(IlExitKind.CutPoint, null, index);
			}
			if (isStart && state.Incoming is { } exception && state.Code.Regions.FindDispatch(index) is { } region)
			{
				isStart = false;
				if (handlers.Dispatch(state, region, exception) is { } end)
				{
					return end;
				}
				continue;
			}
			isStart = false;
			if (index >= state.Code.Instructions.Length)
			{
				throw IlEvaluationException.Invalid("the method does not end with ret");
			}
			if (++steps > context.Terms.Limits.TermWork)
			{
				throw new StubException(StubReason.WorkLimit);
			}
			visited?.Add(index);
			state.Code.Arrive(index, state);
			if (!state.Code.Regions.All.IsEmpty)
			{
				if (state.StackDepth > 0 && state.Code.Regions.All.Any(r => r.Start == index))
				{
					throw IlEvaluationException.Invalid("a block that starts with values on the stack");
				}
				context.Recorder.Way = handlers.GetWay(state);
			}
			if (Execute(state, index, visited) is { } exit)
			{
				// Code in place of a call throws from where the call is.
				return exit.Kind is IlExitKind.Throw && exit.Way is null ? exit with { Way = context.Recorder.Way } : exit;
			}
		}
	}

	/// <summary>
	/// Evaluates an instruction with its prefixes and moves on to the next one.
	/// </summary>
	private IlExit? Execute(IlState state, int index, ISet<int>? visited)
	{
		bool isVolatile = false;
		bool isReadOnly = false;
		ManagedType? constraint = null;
		CilInstruction instruction = state.Code.Instructions[index];
		while (instruction.OpCode.OpCodeType is CilOpCodeType.Prefix)
		{
			switch (instruction.OpCode.Code)
			{
				case CilCode.Volatile:
					isVolatile = true;
					break;
				case CilCode.Readonly:
					isReadOnly = true;
					break;
				case CilCode.Constrained:
					constraint = GetType(state, index);
					break;
				default:
					throw Unknown(instruction);
			}
			if (++index >= state.Code.Instructions.Length)
			{
				throw IlEvaluationException.Invalid("a prefix without an instruction");
			}
			visited?.Add(index);
			instruction = state.Code.Instructions[index];
		}
		CilCode code = instruction.OpCode.Code;
		CheckPrefixes(code, isVolatile, isReadOnly, constraint is not null);
		state.MoveTo(index);
		return Execute(state, index, instruction, isVolatile, isReadOnly, constraint);
	}

	private IlExit? Execute(IlState state, int index, CilInstruction instruction, bool isVolatile, bool isReadOnly, ManagedType? constraint)
	{
		CilCode code = instruction.OpCode.Code;
		TermFactory terms = context.Terms;
		if (instruction.IsLdcI4())
		{
			state.Push(new IlValue(terms.SignedConstant(instruction.GetLdcI4Constant(), 32), IlStackKind.Int32, null));
			return null;
		}
		if (instruction.IsLdarg())
		{
			LoadSlot(state, state.GetArgument(instruction));
			return null;
		}
		if (instruction.IsStarg())
		{
			StoreSlot(state, index, state.GetArgument(instruction));
			return null;
		}
		if (instruction.IsLdloc())
		{
			LoadSlot(state, state.GetLocal(instruction));
			return null;
		}
		if (instruction.IsStloc())
		{
			StoreSlot(state, index, state.GetLocal(instruction));
			return null;
		}
		switch (code)
		{
			case CilCode.Nop:
				return null;
			case CilCode.Dup:
				IlValue top = state.Pop();
				state.Push(top);
				state.Push(top);
				return null;
			case CilCode.Pop:
				state.Pop();
				return null;
			case CilCode.Ldc_I8:
				state.Push(new IlValue(terms.SignedConstant((long)instruction.Operand!, 64), IlStackKind.Int64, null));
				return null;
			case CilCode.Ldc_R4:
				state.Push(new IlValue(terms.Constant(NumberConstants.GetNativeBits((float)instruction.Operand!), 32), IlStackKind.Float32, null));
				return null;
			case CilCode.Ldc_R8:
				state.Push(new IlValue(terms.Constant(NumberConstants.GetNativeBits((double)instruction.Operand!), 64), IlStackKind.Float64, null));
				return null;
			case CilCode.Ldstr:
				string text = instruction.Operand as string ?? throw IlEvaluationException.Invalid("ldstr without a string");
				state.Push(new IlValue(terms.StringLiteral(text), IlStackKind.Reference, context.Model.StringType));
				return null;
			case CilCode.Ldnull:
				state.Push(new IlValue(terms.Null(), IlStackKind.Reference, null));
				return null;
			case CilCode.Ldtoken:
				LoadToken(state, index);
				return null;
			case CilCode.Ldarga or CilCode.Ldarga_S:
				LoadSlotAddress(state, state.GetArgument(instruction));
				return null;
			case CilCode.Ldloca or CilCode.Ldloca_S:
				LoadSlotAddress(state, state.GetLocal(instruction));
				return null;

			case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un
				or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Shl or CilCode.Shr or CilCode.Shr_Un:
				IlValue right = state.Pop();
				IlValue left = state.Pop();
				state.Push(IlNumbers.Combine(terms, context.Recorder, index, code, left, right));
				return null;
			case CilCode.Neg:
				state.Push(IlNumbers.Negate(terms, state.Pop()));
				return null;
			case CilCode.Not:
				state.Push(IlNumbers.Complement(terms, state.Pop()));
				return null;
			case CilCode.Conv_I1 or CilCode.Conv_U1 or CilCode.Conv_I2 or CilCode.Conv_U2 or CilCode.Conv_I4 or CilCode.Conv_U4 or CilCode.Conv_I8 or CilCode.Conv_U8
				or CilCode.Conv_I or CilCode.Conv_U or CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un:
				state.Push(IlNumbers.Convert(terms, code, state.Pop()));
				return null;
			case CilCode.Ceq or CilCode.Cgt or CilCode.Cgt_Un or CilCode.Clt or CilCode.Clt_Un:
				state.Push(new IlValue(terms.ZeroExtend(PopComparison(state, code), 32), IlStackKind.Int32, null));
				return null;

			case CilCode.Br or CilCode.Br_S:
				Jump(state, index);
				return null;
			case CilCode.Brtrue or CilCode.Brtrue_S:
				Branch(state, index, terms.Not(IlNumbers.IsFalse(terms, state.Pop())));
				return null;
			case CilCode.Brfalse or CilCode.Brfalse_S:
				Branch(state, index, IlNumbers.IsFalse(terms, state.Pop()));
				return null;
			case CilCode.Beq or CilCode.Beq_S or CilCode.Bne_Un or CilCode.Bne_Un_S or CilCode.Blt or CilCode.Blt_S or CilCode.Blt_Un or CilCode.Blt_Un_S
				or CilCode.Ble or CilCode.Ble_S or CilCode.Ble_Un or CilCode.Ble_Un_S or CilCode.Bgt or CilCode.Bgt_S or CilCode.Bgt_Un or CilCode.Bgt_Un_S
				or CilCode.Bge or CilCode.Bge_S or CilCode.Bge_Un or CilCode.Bge_Un_S:
				Branch(state, index, PopComparison(state, code));
				return null;
			case CilCode.Switch:
				Switch(state, index);
				return null;
			case CilCode.Ret:
				return Return(state, index);
			case CilCode.Throw:
				return Throw(state, index);
			case CilCode.Rethrow:
				return handlers.Rethrow(state, index);
			case CilCode.Leave or CilCode.Leave_S:
				hasBranched = true;
				handlers.Leave(state, index);
				return null;
			case CilCode.Endfinally:
				return handlers.EndFinally(state, index);

			case CilCode.Ldfld:
				fields.Load(state, index, isVolatile);
				return null;
			case CilCode.Ldflda:
				fields.LoadAddress(state, index);
				return null;
			case CilCode.Stfld:
				fields.Store(state, index, isVolatile);
				return null;
			case CilCode.Ldsfld:
				fields.LoadStatic(state, index, isVolatile);
				return null;
			case CilCode.Ldsflda:
				fields.LoadStaticAddress(state, index);
				return null;
			case CilCode.Stsfld:
				fields.StoreStatic(state, index, isVolatile);
				return null;
			case CilCode.Ldobj:
				fields.LoadIndirect(state, index, new IlAccess(GetType(state, index)), isVolatile);
				return null;
			case CilCode.Stobj:
				fields.StoreIndirect(state, index, new IlAccess(GetType(state, index)), isVolatile);
				return null;
			case CilCode.Initobj:
				fields.Clear(state, index, GetType(state, index));
				return null;

			case CilCode.Newarr:
				arrays.Create(state, index, GetType(state, index));
				return null;
			case CilCode.Ldlen:
				arrays.LoadLength(state, index);
				return null;
			case CilCode.Ldelem:
				arrays.Load(state, index, new IlAccess(GetType(state, index)));
				return null;
			case CilCode.Stelem:
				arrays.Store(state, index, new IlAccess(GetType(state, index)));
				return null;
			case CilCode.Ldelema:
				arrays.LoadAddress(state, index, GetType(state, index), isReadOnly);
				return null;

			case CilCode.Box when IsOnlyTestedForNull(state, index):
				types.BoxForTest(state, index, GetType(state, index));
				return null;
			case CilCode.Box:
				types.Box(state, index, GetType(state, index));
				return null;
			case CilCode.Castclass:
				types.Cast(state, index, GetType(state, index));
				return null;
			case CilCode.Unbox:
				types.Unbox(state, index, GetType(state, index));
				return null;
			case CilCode.Unbox_Any:
				types.UnboxAny(state, index, GetType(state, index));
				return null;
			case CilCode.Isinst:
				types.Test(state, GetType(state, index));
				return null;

			case CilCode.Call:
				return calls.Call(state, index, hasBranched, emptyCalls.Contains(index));
			case CilCode.Callvirt:
				return calls.CallVirtual(state, index, constraint);
			case CilCode.Newobj:
				return calls.Create(state, index);
			case CilCode.Ldftn:
				calls.LoadFunction(state, index);
				return null;

			default:
				ExecuteTyped(state, index, instruction, isVolatile);
				return null;
		}
	}

	/// <summary>
	/// Whether a value of a generic parameter is only boxed to compare the box with null.
	/// </summary>
	private static bool IsOnlyTestedForNull(IlState state, int index)
	{
		ImmutableArray<CilInstruction> code = state.Code.Instructions;
		return code[index].Operand is TypeSpecification { Signature: GenericParameterSignature } && index + 2 < code.Length
			&& (code[index + 1].OpCode.Code is CilCode.Brtrue or CilCode.Brtrue_S or CilCode.Brfalse or CilCode.Brfalse_S
				|| (code[index + 1].OpCode.Code is CilCode.Ldnull && code[index + 2].OpCode.Code is CilCode.Ceq or CilCode.Cgt_Un));
	}

	/// <summary>
	/// The instructions that have the type of a value in their name.
	/// </summary>
	private void ExecuteTyped(IlState state, int index, CilInstruction instruction, bool isVolatile)
	{
		CilCode code = instruction.OpCode.Code;
		(IlStackKind kind, int width) = code switch
		{
			CilCode.Ldind_I1 or CilCode.Ldind_U1 or CilCode.Stind_I1 or CilCode.Ldelem_I1 or CilCode.Ldelem_U1 or CilCode.Stelem_I1 => (IlStackKind.Int32, 8),
			CilCode.Ldind_I2 or CilCode.Ldind_U2 or CilCode.Stind_I2 or CilCode.Ldelem_I2 or CilCode.Ldelem_U2 or CilCode.Stelem_I2 => (IlStackKind.Int32, 16),
			CilCode.Ldind_I4 or CilCode.Ldind_U4 or CilCode.Stind_I4 or CilCode.Ldelem_I4 or CilCode.Ldelem_U4 or CilCode.Stelem_I4 => (IlStackKind.Int32, 32),
			CilCode.Ldind_I8 or CilCode.Stind_I8 or CilCode.Ldelem_I8 or CilCode.Stelem_I8 => (IlStackKind.Int64, 64),
			CilCode.Ldind_I or CilCode.Stind_I or CilCode.Ldelem_I or CilCode.Stelem_I => (IlStackKind.NativeInt, 64),
			CilCode.Ldind_R4 or CilCode.Stind_R4 or CilCode.Ldelem_R4 or CilCode.Stelem_R4 => (IlStackKind.Float32, 32),
			CilCode.Ldind_R8 or CilCode.Stind_R8 or CilCode.Ldelem_R8 or CilCode.Stelem_R8 => (IlStackKind.Float64, 64),
			CilCode.Ldind_Ref or CilCode.Stind_Ref or CilCode.Ldelem_Ref or CilCode.Stelem_Ref => (IlStackKind.Reference, 64),
			_ => throw Unknown(instruction),
		};
		bool? isSigned = code switch
		{
			CilCode.Ldind_I1 or CilCode.Ldind_I2 or CilCode.Ldelem_I1 or CilCode.Ldelem_I2 => true,
			CilCode.Ldind_U1 or CilCode.Ldind_U2 or CilCode.Ldelem_U1 or CilCode.Ldelem_U2 => false,
			_ => null,
		};
		IlAccess access = new(null, kind, width, isSigned);
		switch (code)
		{
			case >= CilCode.Ldind_I1 and <= CilCode.Ldind_Ref:
				fields.LoadIndirect(state, index, access, isVolatile);
				break;
			case (>= CilCode.Stind_Ref and <= CilCode.Stind_R8) or CilCode.Stind_I:
				fields.StoreIndirect(state, index, access, isVolatile);
				break;
			case >= CilCode.Ldelem_I1 and <= CilCode.Ldelem_Ref:
				arrays.Load(state, index, access);
				break;
			default:
				arrays.Store(state, index, access);
				break;
		}
	}

	private void LoadSlot(IlState state, IlSlot slot)
	{
		state.Push(slot.Address is null ? slot.Value! : context.FromLocation(context.Memory.Load(slot.Address, slot.Type), slot.Type));
	}

	private void StoreSlot(IlState state, int index, IlSlot slot)
	{
		Term value = context.ToLocation(state.Pop(), slot.Type);
		if (slot.Address is null)
		{
			slot.Value = context.FromLocation(value, slot.Type);
		}
		else
		{
			expansion?.Overwrite(state, slot);
			context.Memory.Store(index, slot.Address, slot.Type, value);
		}
	}

	private void LoadSlotAddress(IlState state, IlSlot slot)
	{
		ManagedType type = context.Model.GetByReferenceType(slot.Type);
		if (slot.Address is not null)
		{
			state.Push(new IlValue(slot.Address, IlStackKind.ByReference, type));
			return;
		}
		int number = PrivateVariableStart + (state.Locals.Contains(slot) ? state.Locals.IndexOf(slot) : state.Locals.Length + state.Arguments.IndexOf(slot));
		state.Push(new IlValue(context.Terms.VariableAddress(number, slot.Type), IlStackKind.ByReference, type, new IlSlotPart(slot, [])));
	}

	/// <summary>
	/// <c>ldtoken</c>: a handle, which is a structure around a pointer of the runtime.
	/// </summary>
	private void LoadToken(IlState state, int index)
	{
		(Term token, string name) = state.Code.Instructions[index].Operand switch
		{
			ITypeDefOrRef => (context.Terms.TypeToken(GetType(state, index)), "RuntimeTypeHandle"),
			// A member reference can stand for a method as well.
			IFieldDescriptor field and (FieldDefinition or MemberReference { IsField: true }) => (context.Terms.FieldHandle(context.Members.GetField(field, state.Method)), "RuntimeFieldHandle"),
			_ => throw IlEvaluationException.Unknown("ldtoken of a method"),
		};
		foreach (TypeDefinition type in context.Model.ObjectType.Definition!.DeclaringModule!.TopLevelTypes)
		{
			if (type.Name?.Value == name && type.Namespace?.Value == "System")
			{
				ManagedType handle = context.Model.GetManagedType(type);
				state.Push(new IlValue(context.Terms.Aggregate(handle, [token]), IlStackKind.Struct, handle));
				return;
			}
		}
		throw new StubException(StubReason.UnresolvedMetadata, name);
	}

	private Term PopComparison(IlState state, CilCode code)
	{
		IlValue right = state.Pop();
		IlValue left = state.Pop();
		return IlNumbers.Compare(context.Terms, code, left, right);
	}

	private void Branch(IlState state, int index, Term condition)
	{
		hasBranched = true;
		if (Decide(state, condition))
		{
			Jump(state, index);
		}
	}

	private bool Decide(IlState state, Term condition)
	{
		if (condition.Contains(TermContents.Inexpressible))
		{
			throw IlEvaluationException.Undefined($"a branch depends on {condition}");
		}
		// The other way would only be possible if a check had failed before, or a fact on entry did not hold. A finally block can have a test
		// that is only needed for exceptions, and the machine code does not repeat it on the other ways.
		return !state.Code.Regions.All.IsEmpty && ValueRules.TryGetZeroTest(condition, out Term? tested, out bool isZeroIfTrue) && tested.IsReference && context.Recorder.KnownNonNull.Contains(tested)
			? !isZeroIfTrue
			: decisions.Decide(condition);
	}

	private void Jump(IlState state, int index)
	{
		hasBranched = true;
		state.Next = state.Code.GetTargets(index)[0];
	}

	private void Switch(IlState state, int index)
	{
		hasBranched = true;
		IlValue value = state.Pop();
		if (value.Kind is not IlStackKind.Int32)
		{
			throw IlEvaluationException.Invalid($"switch on a value of kind {value.Kind}");
		}
		int position = 0;
		foreach (int target in state.Code.GetTargets(index))
		{
			if (Decide(state, context.Terms.Equal(value.Term, context.Terms.Constant((UInt128)position++, 32))))
			{
				state.Next = target;
				return;
			}
		}
	}

	private IlExit Return(IlState state, int index)
	{
		ManagedType type = state.Method.ReturnType;
		Term? value = type.Kind is ManagedTypeKind.Void ? null : context.ToLocation(state.Pop(), type);
		return state.StackDepth == 0
			? new IlExit(IlExitKind.Return, value, index)
			: throw IlEvaluationException.Invalid("ret leaves values on the stack");
	}

	/// <summary>
	/// <c>throw</c>: null throws another exception.
	/// </summary>
	private IlExit Throw(IlState state, int index)
	{
		IlValue value = state.Pop();
		if (value.Kind is not IlStackKind.Reference)
		{
			throw IlEvaluationException.Invalid($"throw of a value of kind {value.Kind}");
		}
		context.Recorder.CheckNotNull(index, value.Term);
		return new IlExit(IlExitKind.Throw, value.Term, index);
	}

	private ManagedType GetType(IlState state, int index)
	{
		CilInstruction instruction = state.Code.Instructions[index];
		if (instruction.Operand is not ITypeDefOrRef operand)
		{
			throw IlEvaluationException.Invalid($"instruction {index} names no type");
		}
		ManagedType type = context.Members.GetType(operand, state.Method);
		context.Trace.Members.Add(new IlMemberUse(state.Method, index, instruction.OpCode.Code, type, null));
		return type;
	}

	private static void CheckPrefixes(CilCode code, bool isVolatile, bool isReadOnly, bool isConstrained)
	{
		bool isAllowed = (!isVolatile || code is CilCode.Ldfld or CilCode.Stfld or CilCode.Ldsfld or CilCode.Stsfld or CilCode.Ldobj or CilCode.Stobj
				or (>= CilCode.Ldind_I1 and <= CilCode.Ldind_Ref) or (>= CilCode.Stind_Ref and <= CilCode.Stind_R8) or CilCode.Stind_I)
			&& (!isReadOnly || code is CilCode.Ldelema)
			&& (!isConstrained || code is CilCode.Callvirt);
		if (!isAllowed)
		{
			throw IlEvaluationException.Invalid($"{code} has a prefix that does not belong to it");
		}
	}

	private static IlEvaluationException Unknown(CilInstruction instruction)
	{
		return IlEvaluationException.Unknown(instruction.OpCode.Mnemonic);
	}
}
