using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using LibCpp2IL.BinaryStructures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Runs IL code on the memory of the emulated process, with the same objects that the machine code uses.
/// </summary>
/// <remarks>
/// The rules are those of the standard for IL, and where it leaves something open, those of the runtime of IL2CPP: how numbers are
/// converted that do not fit, for example. Everything that the code calls runs as the machine code of the game. So one method is compared
/// at a time, and it makes no difference what the native compiler has put into its callers.
/// </remarks>
internal sealed class IlMachine
{
	private const ulong FrameStart = 0x1800000000;
	private const int FrameSpace = 4 << 20;

	private readonly EmulatedMachine machine;
	private readonly EmulatedMemory memory;
	private readonly RuntimeStructures structures;
	private readonly WitnessTypes types;
	private ulong nextFrame = FrameStart + 64;

	/// <param name="machine">The machine that runs everything that is called.</param>
	/// <param name="structures">The structures of the runtime.</param>
	public IlMachine(EmulatedMachine machine, RuntimeStructures structures)
	{
		this.machine = machine;
		this.structures = structures;
		memory = machine.Memory;
		types = structures.Types;
		memory.Add("frame", FrameStart, new byte[FrameSpace]);
	}

	/// <summary>
	/// The method that the code is calling, or null.
	/// </summary>
	public WitnessMethod? Calling { get; private set; }

	/// <summary>
	/// Whether an address is one of a variable of IL code.
	/// </summary>
	public static bool IsVariable(ulong address)
	{
		return address is >= FrameStart and < FrameStart + FrameSpace;
	}

	/// <summary>
	/// Forgets all variables.
	/// </summary>
	public void Reset()
	{
		nextFrame = FrameStart + 64;
		Calling = null;
	}

	/// <summary>
	/// Takes memory for a variable that lives until the end of the run.
	/// </summary>
	public ulong TakeFrame(int size)
	{
		ulong result = nextFrame;
		nextFrame += (ulong)(Math.Max(size, 1) + 15 & ~15);
		return nextFrame < FrameStart + FrameSpace ? result : throw new BudgetException("stack");
	}

	/// <summary>
	/// Calls the machine code of a method.
	/// </summary>
	public NativeValue CallCode(WitnessMethod method, ReadOnlySpan<NativeValue> arguments)
	{
		if (method.Address == 0 && method.Owner.Name == "System.Threading.Interlocked" && method.Arguments is [{ IsReference: true }])
		{
			return Exchange(method, arguments);
		}
		if (method.Address == 0)
		{
			throw new NotPossibleException("a method without machine code", method.ToString());
		}
		return CallingConvention.Call(machine, method, method.Address, structures.GetMethodInfo(method), CallingConvention.GetArgumentTypes(method, types), arguments, TakeFrame);
	}

	/// <summary>
	/// The two generic methods for one step have no code of their own, because the compiler uses an instruction for them.
	/// </summary>
	private NativeValue Exchange(WitnessMethod method, ReadOnlySpan<NativeValue> arguments)
	{
		if (method.Name is not ("CompareExchange" or "Exchange"))
		{
			throw new NotPossibleException("a method without machine code", method.ToString());
		}
		NativeValue old = NativeValue.OfAddress(memory.ReadNumber(arguments[0].Bits, sizeof(ulong)));
		if (method.Name == "Exchange" || old.Bits == arguments[2].Bits)
		{
			memory.WriteNumber(arguments[0].Bits, sizeof(ulong), arguments[1].Bits);
		}
		return old;
	}

	/// <summary>
	/// Runs IL code.
	/// </summary>
	/// <param name="body">The code.</param>
	/// <param name="method">The method that it belongs to.</param>
	/// <param name="arguments">The object, if there is one, and the arguments.</param>
	/// <returns>The result.</returns>
	/// <exception cref="ManagedException">The code has thrown an exception.</exception>
	public NativeValue Run(IlBody body, WitnessMethod method, ReadOnlySpan<NativeValue> arguments)
	{
		return new Execution(this, body, method, arguments).Run();
	}

	/// <summary>
	/// An exception that leaves a handler, on its way to the code around it.
	/// </summary>
	private sealed class LeavingHandlerException(ulong address) : Exception
	{
		public ulong Address => address;
	}

	/// <summary>
	/// One call of a method.
	/// </summary>
	private sealed class Execution
	{
		private readonly IlMachine owner;
		private readonly EmulatedMemory memory;
		private readonly RuntimeStructures structures;
		private readonly WitnessTypes types;
		private readonly IlBody body;
		private readonly WitnessMethod method;
		private readonly WitnessType[] argumentTypes;
		private readonly ulong[] argumentPlaces;
		private readonly ulong[] localPlaces;
		private readonly Dictionary<IlBody.Clause, ulong> caught = [];
		private readonly List<NativeValue> stack = [];
		private WitnessType? constraint;
		private IlBody.Clause? leaving;
		private int position;
		private NativeValue? result;

		public Execution(IlMachine owner, IlBody body, WitnessMethod method, ReadOnlySpan<NativeValue> arguments)
		{
			this.owner = owner;
			memory = owner.memory;
			structures = owner.structures;
			types = owner.types;
			this.body = body;
			this.method = method;
			argumentTypes = CallingConvention.GetArgumentTypes(method, types);
			argumentPlaces = new ulong[argumentTypes.Length];
			for (int i = 0; i < argumentTypes.Length; i++)
			{
				argumentPlaces[i] = owner.TakeFrame(argumentTypes[i].Size);
				Store(argumentTypes[i], argumentPlaces[i], arguments[i]);
			}
			localPlaces = new ulong[body.Locals.Length];
			for (int i = 0; i < localPlaces.Length; i++)
			{
				localPlaces[i] = owner.TakeFrame(body.Locals[i].Size);
				memory.Write(localPlaces[i], new byte[body.Locals[i].Size]);
			}
		}

		public NativeValue Run()
		{
			try
			{
				RunFrom(0, null);
			}
			catch (LeavingHandlerException exception)
			{
				throw new ManagedException(exception.Address);
			}
			return result ?? default;
		}

		/// <summary>
		/// Runs until the method or the handler ends.
		/// </summary>
		/// <param name="start">The first instruction.</param>
		/// <param name="handler">The handler that runs, or null.</param>
		private void RunFrom(int start, IlBody.Clause? handler)
		{
			position = start;
			while (true)
			{
				int current = position;
				if (current >= body.Steps.Length)
				{
					throw new NotPossibleException("code that ends without a return", method.ToString());
				}
				if (--owner.machine.Budget < 0)
				{
					throw new BudgetException("steps");
				}
				IlBody.Step step = body.Steps[current];
				owner.Calling = null;
				body.Reached[current] = true;
				position = current + 1;
				if (step.Code is CilCode.Endfinally or CilCode.Endfilter && handler is not null || step.Code is CilCode.Ret)
				{
					if (step.Code is CilCode.Ret && !method.Result.IsVoid)
					{
						result = NativeValue.Read(method.Result, Pop().ToBytes(method.Result));
					}
					return;
				}
				try
				{
					if (step.Code is CilCode.Leave or CilCode.Leave_S)
					{
						Leave(current, (int)step.Operand!);
					}
					else
					{
						Execute(step, current);
					}
				}
				catch (ManagedException exception)
				{
					// An exception in a block for the cleanup does not come from the protected part that is left.
					int from = leaving?.HandlerStart ?? current;
					leaving = null;
					ulong address = exception.Address;
					if (!TryHandle(ref address, from, handler))
					{
						throw new LeavingHandlerException(address);
					}
				}
			}
		}

		/// <summary>
		/// Leaves a protected part. All blocks for the cleanup between here and the target run first.
		/// </summary>
		private void Leave(int from, int target)
		{
			stack.Clear();
			foreach (IlBody.Clause clause in body.Clauses.Where(c => c.Kind is CilExceptionHandlerType.Finally && c.Covers(from) && !c.Covers(target)))
			{
				leaving = clause;
				RunHandler(clause);
			}
			leaving = null;
			position = target;
		}

		/// <summary>
		/// Looks for the handler of an exception and goes there.
		/// </summary>
		/// <param name="exception">The exception object. A block for the cleanup can throw another one.</param>
		/// <param name="from">The instruction that has thrown it.</param>
		/// <param name="inside">The handler that is running, or null. Handlers around it are not for this call.</param>
		private bool TryHandle(ref ulong exception, int from, IlBody.Clause? inside)
		{
			WitnessType type = structures.GetObjectType(memory, exception);
			IlBody.Clause[] around = [.. body.Clauses.Where(c => c.Covers(from) && (inside is null || inside.Handles(c.TryStart) && inside.Handles(c.HandlerStart)))];
			foreach (IlBody.Clause clause in around)
			{
				bool isMatch;
				switch (clause.Kind)
				{
					case CilExceptionHandlerType.Exception:
						isMatch = structures.IsAssignable(type, clause.Type!);
						break;
					case CilExceptionHandlerType.Filter:
						stack.Clear();
						Push(NativeValue.OfAddress(exception));
						try
						{
							RunFrom(clause.FilterStart, clause);
							isMatch = Pop().Bits != 0;
						}
						catch (LeavingHandlerException)
						{
							// An exception in the condition counts as no.
							isMatch = false;
						}
						break;
					case CilExceptionHandlerType.Finally or CilExceptionHandlerType.Fault:
						try
						{
							RunHandler(clause);
						}
						catch (ManagedException other)
						{
							// The new exception takes the place of the old one.
							exception = other.Address;
							return TryHandle(ref exception, clause.HandlerStart, inside);
						}
						continue;
					default:
						continue;
				}
				if (isMatch)
				{
					stack.Clear();
					Push(NativeValue.OfAddress(exception));
					caught[clause] = exception;
					position = clause.HandlerStart;
					return true;
				}
			}
			return false;
		}

		private void RunHandler(IlBody.Clause clause)
		{
			int back = position;
			IlBody.Clause? outer = leaving;
			leaving = null;
			stack.Clear();
			try
			{
				RunFrom(clause.HandlerStart, clause);
			}
			catch (LeavingHandlerException exception)
			{
				throw new ManagedException(exception.Address);
			}
			finally
			{
				leaving = outer;
			}
			position = back;
		}

		private void Push(NativeValue value)
		{
			stack.Add(value);
		}

		private NativeValue Pop()
		{
			if (stack.Count == 0)
			{
				throw new NotPossibleException("code that takes something from an empty stack", method.ToString());
			}
			NativeValue value = stack[^1];
			stack.RemoveAt(stack.Count - 1);
			return value;
		}

		private NativeValue Load(WitnessType type, ulong address)
		{
			return NativeValue.Read(type, memory.GetBytes(address, type.Size));
		}

		private void Store(WitnessType type, ulong address, NativeValue value)
		{
			memory.Write(address, value.ToBytes(type));
		}

		private ManagedException CreateException(string name)
		{
			return new ManagedException(structures.NewException(name));
		}

		private ulong PopObject()
		{
			ulong address = Pop().Bits;
			return address != 0 ? address : throw CreateException("NullReferenceException");
		}

		private T Get<T>(object? operand)
		{
			return operand switch
			{
				T value => value,
				NotPossibleException exception => throw exception,
				_ => throw new NotPossibleException("an instruction with another operand", $"{operand}"),
			};
		}

		private WitnessType Library(string name)
		{
			return types.FindLibraryType($"System.{name}");
		}

		private void Execute(IlBody.Step step, int current)
		{
			switch (step.Code)
			{
				case CilCode.Nop or CilCode.Break or CilCode.Volatile or CilCode.Unaligned or CilCode.Readonly or CilCode.Tailcall:
					break;
				case CilCode.Constrained:
					constraint = Get<WitnessType>(step.Operand);
					break;
				case CilCode.Ldnull:
					Push(NativeValue.Null);
					break;
				case CilCode.Ldc_I8:
					Push(NativeValue.Of(Get<long>(step.Operand)));
					break;
				case CilCode.Ldc_R4:
					Push(NativeValue.Of(Get<float>(step.Operand)));
					break;
				case CilCode.Ldc_R8:
					Push(NativeValue.Of(Get<double>(step.Operand)));
					break;
				case CilCode.Ldstr:
					Push(NativeValue.OfAddress(structures.GetLiteral(Get<string>(step.Operand))));
					break;
				case CilCode.Dup:
					Push(stack[^1]);
					break;
				case CilCode.Pop:
					// Only code with a mistake on purpose takes several values away.
					PopArguments(step.Operand is int several ? several : 1);
					break;
				case CilCode.Br or CilCode.Br_S:
					position = Get<int>(step.Operand);
					break;
				case CilCode.Switch:
					uint choice = unchecked((uint)Pop().Bits);
					int[] targets = Get<int[]>(step.Operand);
					if (choice < targets.Length)
					{
						position = targets[choice];
					}
					break;
				case CilCode.Throw:
					throw ManagedException.Create(Pop().Bits);
				case CilCode.Rethrow:
					throw new ManagedException(caught[body.Clauses.First(c => c.Handles(current) && caught.ContainsKey(c))]);
				default:
					if (!TryAccessVariable(step) && !TryBranch(step) && !TryCalculate(step) && !TryConvert(step.Code) && !TryAccessMemory(step) && !TryAccessElement(step) && !TryUseObject(step))
					{
						throw new NotPossibleException($"IL instruction {step.Code}");
					}
					break;
			}
		}

		private bool TryAccessVariable(IlBody.Step step)
		{
			switch (step.Code)
			{
				case CilCode.Ldc_I4 or CilCode.Ldc_I4_S or CilCode.Ldc_I4_M1 or (>= CilCode.Ldc_I4_0 and <= CilCode.Ldc_I4_8):
					Push(NativeValue.Of(Get<int>(step.Operand)));
					return true;
				case CilCode.Ldloc or CilCode.Ldloc_S or CilCode.Ldloc_0 or CilCode.Ldloc_1 or CilCode.Ldloc_2 or CilCode.Ldloc_3:
					int local = Get<int>(step.Operand);
					Push(Load(body.Locals[local], localPlaces[local]));
					return true;
				case CilCode.Stloc or CilCode.Stloc_S or CilCode.Stloc_0 or CilCode.Stloc_1 or CilCode.Stloc_2 or CilCode.Stloc_3:
					local = Get<int>(step.Operand);
					Store(body.Locals[local], localPlaces[local], Pop());
					return true;
				case CilCode.Ldloca or CilCode.Ldloca_S:
					Push(NativeValue.OfAddress(localPlaces[Get<int>(step.Operand)]));
					return true;
				case CilCode.Ldarg or CilCode.Ldarg_S or CilCode.Ldarg_0 or CilCode.Ldarg_1 or CilCode.Ldarg_2 or CilCode.Ldarg_3:
					int argument = Get<int>(step.Operand);
					Push(Load(argumentTypes[argument], argumentPlaces[argument]));
					return true;
				case CilCode.Starg or CilCode.Starg_S:
					argument = Get<int>(step.Operand);
					Store(argumentTypes[argument], argumentPlaces[argument], Pop());
					return true;
				case CilCode.Ldarga or CilCode.Ldarga_S:
					Push(NativeValue.OfAddress(argumentPlaces[Get<int>(step.Operand)]));
					return true;
				default:
					return false;
			}
		}

		private bool TryBranch(IlBody.Step step)
		{
			bool isTrue;
			switch (step.Code)
			{
				case CilCode.Brtrue or CilCode.Brtrue_S:
					isTrue = IsTrue(Pop());
					break;
				case CilCode.Brfalse or CilCode.Brfalse_S:
					isTrue = !IsTrue(Pop());
					break;
				case CilCode.Beq or CilCode.Beq_S:
					isTrue = IlArithmetic.IsEqual(Pop(), Pop());
					break;
				case CilCode.Bne_Un or CilCode.Bne_Un_S:
					isTrue = !IlArithmetic.IsEqual(Pop(), Pop());
					break;
				case CilCode.Blt or CilCode.Blt_S:
					isTrue = CompareTop((a, b) => IlArithmetic.IsLess(a, b, false, false));
					break;
				case CilCode.Blt_Un or CilCode.Blt_Un_S:
					isTrue = CompareTop((a, b) => IlArithmetic.IsLess(a, b, true, true));
					break;
				case CilCode.Bgt or CilCode.Bgt_S:
					isTrue = CompareTop((a, b) => IlArithmetic.IsLess(b, a, false, false));
					break;
				case CilCode.Bgt_Un or CilCode.Bgt_Un_S:
					isTrue = CompareTop((a, b) => IlArithmetic.IsLess(b, a, true, true));
					break;
				// The ones with "or equal" are the opposite of the others, also for numbers without an order.
				case CilCode.Bge or CilCode.Bge_S:
					isTrue = CompareTop((a, b) => !IlArithmetic.IsLess(a, b, false, true));
					break;
				case CilCode.Bge_Un or CilCode.Bge_Un_S:
					isTrue = CompareTop((a, b) => !IlArithmetic.IsLess(a, b, true, false));
					break;
				case CilCode.Ble or CilCode.Ble_S:
					isTrue = CompareTop((a, b) => !IlArithmetic.IsLess(b, a, false, true));
					break;
				case CilCode.Ble_Un or CilCode.Ble_Un_S:
					isTrue = CompareTop((a, b) => !IlArithmetic.IsLess(b, a, true, false));
					break;
				default:
					return false;
			}
			if (isTrue)
			{
				position = Get<int>(step.Operand);
			}
			return true;
		}

		private static bool IsTrue(NativeValue value)
		{
			return value.IsReal ? value.Real != 0 : value.Kind is NativeKind.Int32 ? value.Int32 != 0 : value.Bits != 0;
		}

		private bool CompareTop(Func<NativeValue, NativeValue, bool> compare)
		{
			NativeValue b = Pop();
			NativeValue a = Pop();
			return compare.Invoke(a, b);
		}

		private bool TryCalculate(IlBody.Step step)
		{
			switch (step.Code)
			{
				case CilCode.Ceq:
					Push(NativeValue.Of(IlArithmetic.IsEqual(Pop(), Pop()) ? 1 : 0));
					return true;
				case CilCode.Clt:
					Push(NativeValue.Of(CompareTop((a, b) => IlArithmetic.IsLess(a, b, false, false)) ? 1 : 0));
					return true;
				case CilCode.Clt_Un:
					Push(NativeValue.Of(CompareTop((a, b) => IlArithmetic.IsLess(a, b, true, true)) ? 1 : 0));
					return true;
				case CilCode.Cgt:
					Push(NativeValue.Of(CompareTop((a, b) => IlArithmetic.IsLess(b, a, false, false)) ? 1 : 0));
					return true;
				case CilCode.Cgt_Un:
					Push(NativeValue.Of(CompareTop((a, b) => IlArithmetic.IsLess(b, a, true, true)) ? 1 : 0));
					return true;
				case CilCode.Neg:
					Push(IlArithmetic.Negate(Pop()));
					return true;
				case CilCode.Not:
					NativeValue value = Pop();
					Push(value with { Bits = value.Kind is NativeKind.Int32 ? unchecked((uint)~value.Bits) : ~value.Bits });
					return true;
				case CilCode.Shl or CilCode.Shr or CilCode.Shr_Un:
					NativeValue count = Pop();
					Push(IlArithmetic.Shift(step.Code, Pop(), count));
					return true;
				case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.Div or CilCode.Rem or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Div_Un or CilCode.Rem_Un
					or CilCode.Add_Ovf or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf or CilCode.Sub_Ovf_Un or CilCode.Mul_Ovf or CilCode.Mul_Ovf_Un:
					NativeValue second = Pop();
					Push(IlArithmetic.Calculate(step.Code, Pop(), second, CreateException));
					return true;
				default:
					return false;
			}
		}

		private bool TryConvert(CilCode code)
		{
			if (!IlArithmetic.IsConversion(code))
			{
				return false;
			}
			Push(IlArithmetic.Convert(code, Pop(), CreateException));
			return true;
		}

		private bool TryAccessMemory(IlBody.Step step)
		{
			switch (step.Code)
			{
				case CilCode.Ldfld:
					WitnessField field = Get<WitnessField>(step.Operand);
					NativeValue source = Pop();
					if (field.IsStatic)
					{
						Push(Load(field.Type, FindStatic(field)));
					}
					else
					{
						Push(source.Bytes is { } bytes ? NativeValue.Read(field.Type, bytes.AsSpan(field.Offset)) : Load(field.Type, CheckOwner(field, source.Bits) + (uint)field.Offset));
					}
					return true;
				case CilCode.Ldflda:
					field = Get<WitnessField>(step.Operand);
					Push(NativeValue.OfAddress(CheckOwner(field, Pop().Bits) + (uint)field.Offset));
					return true;
				case CilCode.Stfld:
					field = Get<WitnessField>(step.Operand);
					NativeValue value = Pop();
					Store(field.Type, CheckOwner(field, Pop().Bits) + (uint)field.Offset, value);
					return true;
				case CilCode.Ldsfld:
					field = Get<WitnessField>(step.Operand);
					Push(Load(field.Type, FindStatic(field)));
					return true;
				case CilCode.Ldsflda:
					Push(NativeValue.OfAddress(FindStatic(Get<WitnessField>(step.Operand))));
					return true;
				case CilCode.Stsfld:
					field = Get<WitnessField>(step.Operand);
					Store(field.Type, FindStatic(field), Pop());
					return true;
				case CilCode.Ldobj:
					Push(Load(Get<WitnessType>(step.Operand), CheckPlace(Pop().Bits)));
					return true;
				case CilCode.Stobj:
					value = Pop();
					Store(Get<WitnessType>(step.Operand), CheckPlace(Pop().Bits), value);
					return true;
				case CilCode.Cpobj:
					source = Pop();
					Store(Get<WitnessType>(step.Operand), CheckPlace(Pop().Bits), Load(Get<WitnessType>(step.Operand), CheckPlace(source.Bits)));
					return true;
				case CilCode.Initobj:
					memory.Write(CheckPlace(Pop().Bits), new byte[Get<WitnessType>(step.Operand).Size]);
					return true;
				case CilCode.Localloc:
					int size = (int)Math.Min(Pop().Bits, FrameSpace);
					ulong space = owner.TakeFrame(size);
					memory.Write(space, new byte[size]);
					Push(NativeValue.OfAddress(space));
					return true;
				case CilCode.Sizeof:
					Push(NativeValue.Of(Get<WitnessType>(step.Operand).Size));
					return true;
			}
			if (FindIndirectType(step.Code) is not { } type)
			{
				return false;
			}
			if (step.Code is >= CilCode.Ldind_I1 and <= CilCode.Ldind_Ref)
			{
				Push(Load(type, CheckPlace(Pop().Bits)));
				return true;
			}
			NativeValue stored = Pop();
			Store(type, CheckPlace(Pop().Bits), stored);
			return true;
		}

		/// <summary>
		/// References from the code are never null. If one is, it comes from an object that is null.
		/// </summary>
		private ulong CheckPlace(ulong address)
		{
			return address != 0 ? address : throw CreateException("NullReferenceException");
		}

		private ulong CheckOwner(WitnessField field, ulong address)
		{
			return field.IsStatic ? throw new NotPossibleException("a static field of an object", field.Name) : CheckPlace(address);
		}

		private WitnessType? FindIndirectType(CilCode code)
		{
			return code switch
			{
				CilCode.Ldind_I1 or CilCode.Stind_I1 => Library("SByte"),
				CilCode.Ldind_U1 => Library("Byte"),
				CilCode.Ldind_I2 or CilCode.Stind_I2 => Library("Int16"),
				CilCode.Ldind_U2 => Library("UInt16"),
				CilCode.Ldind_I4 or CilCode.Ldind_U4 or CilCode.Stind_I4 => Library("Int32"),
				CilCode.Ldind_I8 or CilCode.Stind_I8 => Library("Int64"),
				CilCode.Ldind_I or CilCode.Stind_I => Library("IntPtr"),
				CilCode.Ldind_R4 or CilCode.Stind_R4 => Library("Single"),
				CilCode.Ldind_R8 or CilCode.Stind_R8 => Library("Double"),
				CilCode.Ldind_Ref or CilCode.Stind_Ref => types.ObjectType,
				_ => null,
			};
		}

		private ulong FindStatic(WitnessField field)
		{
			if (field.IsConstant || !field.IsStatic)
			{
				throw new NotPossibleException("a constant in the place of a field", field.Name);
			}
			if (field.IsOfThread)
			{
				return structures.GetThreadStatics(field.Owner) + (uint)RuntimeStructures.GetThreadOffset(field);
			}
			structures.Construct(field.Owner);
			return structures.GetStatics(field.Owner) + (uint)field.Offset;
		}

		private bool TryAccessElement(IlBody.Step step)
		{
			switch (step.Code)
			{
				case CilCode.Ldlen:
					Push(NativeValue.OfAddress((ulong)RuntimeStructures.ReadLength(memory, PopObject())));
					return true;
				case CilCode.Newarr:
					long length = Pop().Wide;
					if (length < 0)
					{
						throw CreateException("OverflowException");
					}
					Push(NativeValue.OfAddress(structures.NewArray(types.GetArray(Get<WitnessType>(step.Operand)), length)));
					return true;
				case CilCode.Ldelema:
					long index = Pop().Wide;
					Push(NativeValue.OfAddress(FindElement(PopObject(), index)));
					return true;
			}
			WitnessType? type = step.Code switch
			{
				CilCode.Ldelem or CilCode.Stelem => Get<WitnessType>(step.Operand),
				CilCode.Ldelem_I1 or CilCode.Stelem_I1 => Library("SByte"),
				CilCode.Ldelem_U1 => Library("Byte"),
				CilCode.Ldelem_I2 or CilCode.Stelem_I2 => Library("Int16"),
				CilCode.Ldelem_U2 => Library("UInt16"),
				CilCode.Ldelem_I4 or CilCode.Ldelem_U4 or CilCode.Stelem_I4 => Library("Int32"),
				CilCode.Ldelem_I8 or CilCode.Stelem_I8 => Library("Int64"),
				CilCode.Ldelem_I or CilCode.Stelem_I => Library("IntPtr"),
				CilCode.Ldelem_R4 or CilCode.Stelem_R4 => Library("Single"),
				CilCode.Ldelem_R8 or CilCode.Stelem_R8 => Library("Double"),
				CilCode.Ldelem_Ref or CilCode.Stelem_Ref => types.ObjectType,
				_ => null,
			};
			if (type is null)
			{
				return false;
			}
			if (step.Code is CilCode.Ldelem or (>= CilCode.Ldelem_I1 and <= CilCode.Ldelem_Ref))
			{
				long number = Pop().Wide;
				Push(Load(type, FindElement(PopObject(), number)));
				return true;
			}
			NativeValue value = Pop();
			long place = Pop().Wide;
			ulong array = PopObject();
			// IL2CPP first tests the type and then the position.
			if (structures.GetObjectType(memory, array).Element is { IsReference: true } wanted && value.Bits != 0 && !structures.IsAssignable(structures.GetObjectType(memory, value.Bits), wanted))
			{
				throw CreateException("ArrayTypeMismatchException");
			}
			Store(type, FindElement(array, place), value);
			return true;
		}

		private ulong FindElement(ulong array, long index)
		{
			WitnessType type = structures.GetObjectType(memory, array);
			WitnessType element = type.Element ?? throw new NotPossibleException("an element of something that is no array", type.Name);
			return index >= 0 && index < RuntimeStructures.ReadLength(memory, array)
				? array + (ulong)(RuntimeStructures.ArrayHeaderSize + index * element.Size)
				: throw CreateException("IndexOutOfRangeException");
		}

		private bool TryUseObject(IlBody.Step step)
		{
			switch (step.Code)
			{
				case CilCode.Newobj:
					NewObject(step.Operand);
					return true;
				case CilCode.Call or CilCode.Callvirt:
					Call(step.Operand, step.Code is CilCode.Callvirt);
					constraint = null;
					return true;
				case CilCode.Ldftn:
					Push(NativeValue.OfAddress(structures.GetMethodInfo(Get<WitnessMethod>(step.Operand))));
					return true;
				case CilCode.Ldvirtftn:
					WitnessMethod wanted = Get<WitnessMethod>(step.Operand);
					WitnessType target = structures.GetObjectType(memory, PopObject());
					Push(NativeValue.OfAddress(structures.GetMethodInfo(wanted.IsVirtual ? structures.FindImplementation(target, wanted) : wanted)));
					return true;
				case CilCode.Isinst:
					ulong tested = Pop().Bits;
					Push(NativeValue.OfAddress(tested != 0 && IsInstance(tested, Get<WitnessType>(step.Operand)) ? tested : 0));
					return true;
				case CilCode.Castclass:
					Cast(Get<WitnessType>(step.Operand));
					return true;
				case CilCode.Box:
					WitnessType type = Get<WitnessType>(step.Operand);
					NativeValue value = Pop();
					ulong copy = owner.TakeFrame(type.Size);
					Store(type, copy, value);
					Push(NativeValue.OfAddress(structures.Box(type, copy)));
					return true;
				case CilCode.Unbox:
					Push(NativeValue.OfAddress(Unbox(Get<WitnessType>(step.Operand), PopObject())));
					return true;
				case CilCode.Unbox_Any:
					type = Get<WitnessType>(step.Operand);
					if (!type.IsValueType)
					{
						Cast(type);
					}
					else if (type.IsNullable)
					{
						PushNullable(type, Pop().Bits);
					}
					else
					{
						Push(Load(type, Unbox(type, PopObject())));
					}
					return true;
				case CilCode.Ldtoken:
					ulong token = step.Operand switch
					{
						WitnessType known => structures.GetTypeInfo(known),
						WitnessField field => structures.GetFieldInfo(field),
						WitnessMethod known => structures.GetMethodInfo(known),
						_ => Get<ulong>(step.Operand),
					};
					Push(new NativeValue(NativeKind.Structure, 0, BitConverter.GetBytes(token)));
					return true;
				default:
					return false;
			}
		}

		private bool IsInstance(ulong address, WitnessType type)
		{
			return structures.IsAssignable(structures.GetObjectType(memory, address), type);
		}

		private void Cast(WitnessType type)
		{
			ulong address = Pop().Bits;
			if (address != 0 && !IsInstance(address, type))
			{
				throw CreateException("InvalidCastException");
			}
			Push(NativeValue.OfAddress(address));
		}

		private ulong Unbox(WitnessType type, ulong address)
		{
			return structures.GetObjectType(memory, address).Underlying == type.Underlying ? address + WitnessType.HeaderSize : throw CreateException("InvalidCastException");
		}

		private void PushNullable(WitnessType type, ulong address)
		{
			byte[] bytes = new byte[type.Size];
			if (address != 0)
			{
				WitnessField hasValue = type.Fields.First(f => !f.IsStatic && f.Type.Kind is Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN);
				WitnessField content = type.Fields.First(f => !f.IsStatic && f != hasValue);
				memory.GetBytes(Unbox(type.Arguments[0], address), content.Type.Size).CopyTo(bytes.AsSpan(content.Offset));
				bytes[hasValue.Offset] = 1;
			}
			Push(new NativeValue(NativeKind.Structure, 0, bytes));
		}

		private NativeValue[] PopArguments(int count)
		{
			NativeValue[] result = new NativeValue[count];
			for (int i = count - 1; i >= 0; i--)
			{
				result[i] = Pop();
			}
			return result;
		}

		private void NewObject(object? operand)
		{
			if (operand is IlBody.ArrayMethod array)
			{
				long[] lengths = [.. PopArguments(array.Type.Number).Select(l => l.Wide)];
				Push(NativeValue.OfAddress(lengths.Any(l => l < 0) ? throw CreateException("OverflowException") : structures.NewArray(array.Type, lengths)));
				return;
			}
			WitnessMethod constructor = Get<WitnessMethod>(operand);
			NativeValue[] arguments = PopArguments(constructor.Parameters.Length);
			WitnessType type = constructor.Owner;
			if (type == types.StringType)
			{
				// Strings have no fixed size, so the runtime has methods that make them. They run on no object.
				WitnessMethod creator = types.StringType.Definition!.Methods!.Where(m => m.Name is "CreateString" or "Ctor" && m.parameterCount == arguments.Length)
					.Select(m => types.Get(m, type, [])).FirstOrDefault(m => m.Parameters.SequenceEqual(constructor.Parameters)) ?? throw new NotPossibleException("a string of another kind");
				Push(Invoke(creator, creator.IsStatic ? arguments : [NativeValue.Null, .. arguments]));
				return;
			}
			structures.Construct(type);
			if (type.IsValueType)
			{
				ulong place = owner.TakeFrame(type.Size);
				memory.Write(place, new byte[type.Size]);
				Invoke(constructor, [NativeValue.OfAddress(place), .. arguments]);
				Push(Load(type, place));
				return;
			}
			NativeValue created = NativeValue.OfAddress(structures.NewObject(type));
			Invoke(constructor, [created, .. arguments]);
			Push(created);
		}

		private void Call(object? operand, bool isVirtual)
		{
			if (operand is IlBody.ArrayMethod array)
			{
				CallArray(array);
				return;
			}
			WitnessMethod called = Get<WitnessMethod>(operand);
			NativeValue[] arguments = PopArguments(called.Parameters.Length + (called.IsStatic ? 0 : 1));
			if (!called.IsStatic)
			{
				called = FindReceiver(called, arguments, isVirtual);
			}
			NativeValue answer = NumberFunctions.TryCall(called, arguments) ?? Invoke(called, arguments);
			if (!called.Result.IsVoid)
			{
				Push(answer);
			}
		}

		private void CallArray(IlBody.ArrayMethod called)
		{
			NativeValue value = called.Name == "Set" ? Pop() : default;
			long[] position = [.. PopArguments(called.Type.Number).Select(i => i.Wide)];
			ulong array = PopObject();
			int[] lengths = RuntimeStructures.ReadLengths(memory, array, called.Type.Number);
			long index = 0;
			for (int i = 0; i < position.Length; i++)
			{
				index = position[i] >= 0 && position[i] < lengths[i] ? index * lengths[i] + position[i] : throw CreateException("IndexOutOfRangeException");
			}
			WitnessType element = called.Type.Element!;
			ulong address = array + (ulong)(RuntimeStructures.ArrayHeaderSize + index * element.Size);
			switch (called.Name)
			{
				case "Get":
					Push(Load(element, address));
					break;
				case "Set":
					Store(element, address, value);
					break;
				case "Address":
					Push(NativeValue.OfAddress(address));
					break;
				default:
					throw new NotPossibleException("another method of an array", called.Name);
			}
		}

		/// <summary>
		/// Finds the method that really runs, and gives it the object in the form that it wants.
		/// </summary>
		private WitnessMethod FindReceiver(WitnessMethod called, NativeValue[] arguments, bool isVirtual)
		{
			if (constraint is { } type)
			{
				if (!type.IsValueType)
				{
					arguments[0] = Load(type, arguments[0].Bits);
				}
				else if (FindOwnMethod(type, called) is { } own)
				{
					return own;
				}
				else
				{
					arguments[0] = NativeValue.OfAddress(structures.Box(type, arguments[0].Bits));
				}
			}
			if (called.Owner.IsValueType)
			{
				return called;
			}
			if (arguments[0].Bits == 0)
			{
				throw CreateException("NullReferenceException");
			}
			if (!isVirtual || !called.IsVirtual)
			{
				return called;
			}
			WitnessType target = structures.GetObjectType(memory, arguments[0].Bits);
			WitnessMethod found = structures.FindImplementation(target, called);
			if (found.Owner.IsValueType)
			{
				arguments[0] = NativeValue.OfAddress(arguments[0].Bits + WitnessType.HeaderSize);
			}
			return found;
		}

		/// <summary>
		/// The code that a structure has for a virtual method, or null if it only has the one of its base type.
		/// </summary>
		private WitnessMethod? FindOwnMethod(WitnessType type, WitnessMethod called)
		{
			WitnessMethod found = structures.FindImplementation(type, called);
			return found.Owner == type ? found : null;
		}

		private NativeValue Invoke(WitnessMethod called, NativeValue[] arguments)
		{
			owner.Calling = called;
			try
			{
				return owner.CallCode(called, arguments);
			}
			catch (ManagedException)
			{
				owner.Calling = null;
				throw;
			}
		}
	}
}
