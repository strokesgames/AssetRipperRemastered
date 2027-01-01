using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The methods of the class library whose code is in the runtime itself and not in the game.
/// </summary>
/// <remarks>
/// A few of them are easy to do here, because they only work with objects. The others are treated like functions of the engine: they are
/// written down and get a random answer. Those that only calculate or change one number run as the machine code that they are.
/// </remarks>
internal sealed class LibraryCalls
{
	private readonly EmulatedMachine machine;
	private readonly EmulatedMemory memory;
	private readonly RuntimeStructures structures;
	private readonly WitnessTypes types;

	/// <param name="machine">The machine.</param>
	/// <param name="structures">The structures of the runtime.</param>
	/// <param name="border">Answers the calls that are not done here.</param>
	/// <param name="findTarget">Finds the function that some code only passes its arguments to, or null.</param>
	public LibraryCalls(EmulatedMachine machine, RuntimeStructures structures, EngineBorder border, Func<ulong, ulong?> findTarget)
	{
		this.machine = machine;
		this.structures = structures;
		memory = machine.Memory;
		types = structures.Types;
		ReflectionCalls reflection = new(machine, structures);
		foreach (Il2CppTypeDefinition type in types.Definitions.Where(t => types.GetAssemblyName(t) is "mscorlib" or "System" or "System.Core" && t.GenericContainer is null))
		{
			foreach (Il2CppMethodDefinition definition in type.Methods ?? [])
			{
				const int InternalCallMark = 0x1000;
				if ((definition.iflags & InternalCallMark) == 0 || definition.MethodPointer == 0 || definition.GenericContainer is not null)
				{
					continue;
				}
				WitnessMethod method = types.Get(definition, types.Get(type, []), []);
				if (RunsAsCode(method))
				{
					continue;
				}
				NativeFunction function = (Find(method) ?? reflection.Find(method)) is { } work ? NativeFunction.Create(method.ToString(), work) : new NativeFunction(method.ToString(), _ =>
				{
					border.Record(method.ToString(), method);
					return FunctionEnd.Return;
				});
				machine.Replace(definition.MethodPointer, function);
				if (findTarget.Invoke(definition.MethodPointer) is { } target)
				{
					machine.Replace(target, function);
				}
			}
		}
	}

	private static bool RunsAsCode(WitnessMethod method)
	{
		return method.Owner.Name is "System.Math" or "System.MathF" or "System.Threading.Interlocked" or "System.Threading.Volatile"
			|| method.FullName is "System.Threading.Thread::MemoryBarrier" or "System.Buffer::InternalMemcpy" or "System.Buffer::InternalMemmove" or "System.Runtime.CompilerServices.RuntimeHelpers::get_OffsetToStringData" or "System.Runtime.CompilerServices.RuntimeHelpers::GetObjectValue"
			|| method.Name is "VolatileRead" or "VolatileWrite";
	}

	private Func<EmulatedMachine, ulong>? Find(WitnessMethod method)
	{
		return method.FullName switch
		{
			"System.Object::GetType" => _ => structures.GetTypeObject(GetObjectType(0)),
			"System.Object::MemberwiseClone" or "System.Array::Clone" => _ => Clone(CheckObject(0)),
			"System.Object::InternalGetHashCode" or "System.Runtime.CompilerServices.RuntimeHelpers::GetHashCode" or "System.Runtime.CompilerServices.RuntimeHelpers::InternalGetHashCode" => m => m.GetArgument(0) is var address && address == 0 ? 0 : (address >> 4) * 2654435761 & int.MaxValue,
			"System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray" => _ => FillArray(),
			"System.String::FastAllocateString" or "System.String::InternalAllocateStr" => m => structures.NewText(new string('\0', CheckLength((int)m.GetArgument(0)))),
			"System.String::InternalIntern" => m => structures.GetLiteral(RuntimeStructures.ReadText(memory, m.GetArgument(0))),
			"System.Array::GetLength" => _ => GetNumber(1) == 0 ? (ulong)GetArray(0).Length : throw Fail("IndexOutOfRangeException"),
			"System.Array::GetLowerBound" => _ => GetNumber(1) == 0 && GetArray(0).Length >= 0 ? 0UL : throw Fail("IndexOutOfRangeException"),
			"System.Array::GetRank" => _ => GetArray(0).Length >= 0 ? 1UL : 0,
			"System.Array::ClearInternal" => _ => ClearArray(),
			"System.Array::FastCopy" => _ => CopyArray(),
			"System.Array::GetValueImpl" => _ => ReadElement(),
			"System.Buffer::_ByteLength" or "System.Buffer::ByteLengthInternal" => _ => GetArray(0) is var array && array.Element.IsPrimitive ? (ulong)(array.Length * array.Element.Size) : ulong.MaxValue,
			"System.Buffer::InternalBlockCopy" or "System.Buffer::BlockCopyInternal" => _ => CopyBytes(),
			"System.Enum::InternalHasFlag" => _ => (GetEnumValue(0) & GetEnumValue(1)) == GetEnumValue(1) ? 1UL : 0,
			"System.Enum::get_value" => _ => BoxNumber(),
			"System.Enum::get_hashcode" => _ => (uint)GetEnumValue(0) ^ (uint)(GetEnumValue(0) >> 32),
			"System.Type::internal_from_handle" => m => m.GetArgument(0) is var info && info == 0 ? 0 : structures.GetTypeObject(structures.GetTypeOfInfo(info)),
			"System.Type::type_is_assignable_from" or "System.RuntimeTypeHandle::type_is_assignable_from" => _ => structures.IsAssignable(GetTypeArgument(1), GetTypeArgument(0)) ? 1UL : 0,
			"System.Type::type_is_subtype_of" => _ => IsSubtype(),
			"System.Type::IsInstanceOfType" or "System.RuntimeTypeHandle::IsInstanceOfType" => m => m.GetArgument(1) != 0 && structures.IsAssignable(GetObjectType(1), GetTypeArgument(0)) ? 1UL : 0,
			"System.Threading.Monitor::Enter" or "System.Threading.Monitor::Exit" => m => m.GetArgument(0) != 0 ? 0UL : throw Fail("ArgumentNullException"),
			"System.Threading.Monitor::try_enter_with_atomic_var" => _ => Enter(),
			"System.GC::KeepAlive" or "System.GC::SuppressFinalize" or "System.GC::_SuppressFinalize" or "System.GC::ReRegisterForFinalize" => _ => 0,
			_ => null,
		};
	}

	private ManagedException Fail(string name)
	{
		return new ManagedException(structures.NewException(name));
	}

	private int GetNumber(int index)
	{
		return unchecked((int)machine.GetArgument(index));
	}

	private ulong CheckObject(int index)
	{
		return machine.GetArgument(index) is var address && address != 0 ? address : throw Fail("NullReferenceException");
	}

	private int CheckLength(int length)
	{
		const int MaximumLength = 1 << 20;
		return length < 0 ? throw Fail("OverflowException") : length <= MaximumLength ? length : throw new BudgetException("memory");
	}

	private WitnessType GetObjectType(int index)
	{
		return structures.GetObjectType(memory, CheckObject(index));
	}

	private WitnessType GetTypeArgument(int index)
	{
		return structures.GetTypeOfObject(memory, CheckObject(index));
	}

	private ulong GetEnumValue(int index)
	{
		return memory.ReadNumber(CheckObject(index) + WitnessType.HeaderSize, GetObjectType(index).Size);
	}

	private ulong BoxNumber()
	{
		return structures.Box(GetObjectType(0).Underlying, CheckObject(0) + WitnessType.HeaderSize);
	}

	private (ulong Start, int Length, WitnessType Element) GetArray(int index)
	{
		ulong address = CheckObject(index);
		WitnessType type = structures.GetObjectType(memory, address);
		return type.IsArray && type.Number == 1 ? (address + RuntimeStructures.ArrayHeaderSize, RuntimeStructures.ReadLength(memory, address), type.Element!) : throw new NotPossibleException("an array with several dimensions", type.Name);
	}

	private ulong Clone(ulong address)
	{
		WitnessType type = structures.GetObjectType(memory, address);
		if (type == types.StringType)
		{
			return structures.NewText(RuntimeStructures.ReadText(memory, address));
		}
		int size = type.IsArray ? RuntimeStructures.ArrayHeaderSize + RuntimeStructures.ReadLength(memory, address) * type.Element!.Size : type.InstanceSize;
		ulong copy = type.IsArray ? structures.NewArray(type, RuntimeStructures.ReadLength(memory, address)) : structures.NewObject(type);
		memory.Write(copy + WitnessType.HeaderSize, memory.ReadBytes(address + WitnessType.HeaderSize, size - WitnessType.HeaderSize));
		return copy;
	}

	/// <summary>
	/// Copies the numbers that the compiler has put into the file for an array.
	/// </summary>
	private ulong FillArray()
	{
		(ulong start, int length, WitnessType element) = GetArray(0);
		WitnessField field = structures.FindField(machine.GetArgument(1)) ?? throw new NotPossibleException("numbers for an array that nobody has");
		byte[] bytes = field.Definition.StaticArrayInitialValue ?? [];
		int size = length * element.Size;
		if (bytes.Length < size)
		{
			throw new NotPossibleException("numbers for an array that nobody has", field.Name);
		}
		memory.Write(start, bytes.AsSpan(0, size));
		return 0;
	}

	private ulong ClearArray()
	{
		(ulong start, int length, WitnessType element) = GetArray(0);
		int first = GetNumber(1);
		int count = GetNumber(2);
		if (first < 0 || count < 0 || first > length - count)
		{
			throw Fail("IndexOutOfRangeException");
		}
		memory.Write(start + (ulong)(first * element.Size), new byte[count * element.Size]);
		return 0;
	}

	/// <summary>
	/// Copies elements if nothing has to be converted. The class library does the rest itself.
	/// </summary>
	private ulong CopyArray()
	{
		(ulong from, int fromLength, WitnessType fromElement) = GetArray(0);
		(ulong to, int toLength, WitnessType toElement) = GetArray(2);
		int first = GetNumber(1);
		int target = GetNumber(3);
		int count = GetNumber(4);
		if (first > fromLength - count || target > toLength - count)
		{
			return 0;
		}
		if (fromElement != toElement && (fromElement.IsValueType || toElement.IsValueType || !structures.IsAssignable(fromElement, toElement)))
		{
			return 0;
		}
		int size = fromElement.Size;
		memory.Write(to + (ulong)(target * size), memory.ReadBytes(from + (ulong)(first * size), count * size));
		return 1;
	}

	private ulong ReadElement()
	{
		(ulong start, int length, WitnessType element) = GetArray(0);
		int index = GetNumber(1);
		return index >= 0 && index < length ? structures.Box(element, start + (ulong)(index * element.Size)) : throw Fail("IndexOutOfRangeException");
	}

	private ulong CopyBytes()
	{
		(ulong from, int fromLength, WitnessType fromElement) = GetArray(0);
		(ulong to, int toLength, WitnessType toElement) = GetArray(2);
		int first = GetNumber(1);
		int target = GetNumber(3);
		int count = GetNumber(4);
		if (first > fromLength * fromElement.Size - count || target > toLength * toElement.Size - count)
		{
			return 0;
		}
		memory.Write(to + (ulong)target, memory.ReadBytes(from + (ulong)first, count));
		return 1;
	}

	private ulong IsSubtype()
	{
		WitnessType type = GetTypeArgument(0);
		WitnessType other = GetTypeArgument(1);
		bool withInterfaces = (machine.GetArgument(2) & 0xFF) != 0;
		return type.Extends(other) || withInterfaces && structures.IsAssignable(type, other) ? 1UL : 0;
	}

	private ulong Enter()
	{
		CheckObject(0);
		memory.WriteNumber(machine.GetArgument(2), 1, 1);
		return 0;
	}
}
