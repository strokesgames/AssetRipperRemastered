using Iced.Intel;
using LibCpp2IL;
using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;
using System.Buffers.Binary;
using System.Text;
using Decoder = Iced.Intel.Decoder;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Does the work of the runtime of IL2CPP: it makes objects, prepares classes, tests types and throws exceptions.
/// </summary>
/// <remarks>
/// The library of a game offers its most important functions to others, by name. Those are the ones that do not run as code here. Everything
/// around them, such as the checks that the generated code calls, runs as it is.
/// </remarks>
internal sealed class RuntimeFunctions
{
	private const int MaximumGlue = 12;
	private const uint CppException = 0xE06D7363;

	private readonly EmulatedMachine machine;
	private readonly EmulatedMemory memory;
	private readonly RuntimeStructures structures;
	private readonly EngineBorder border;
	private readonly WitnessTypes types;

	/// <param name="machine">The machine.</param>
	/// <param name="structures">The structures of the runtime.</param>
	/// <param name="border">Answers for the engine.</param>
	public RuntimeFunctions(EmulatedMachine machine, RuntimeStructures structures, EngineBorder border)
	{
		this.machine = machine;
		memory = machine.Memory;
		this.structures = structures;
		this.border = border;
		types = structures.Types;
		AddExports();
		AddImports();
		AddMetadataFunction();
		AddThreadFunction();
		AddInterfaceFunctions();
		_ = new LibraryCalls(machine, structures, border, FindTarget);
		foreach (Il2CppTypeDefinition type in types.Definitions.Where(t => t.RawBaseType is { } parent && parent.Type is Il2CppTypeEnum.IL2CPP_TYPE_CLASS && WitnessTypes.GetName(parent.CoerceToUnderlyingTypeDefinition()) == "System.MulticastDelegate"))
		{
			foreach (Il2CppMethodDefinition invoke in (type.Methods ?? []).Where(m => m.Name == "Invoke"))
			{
				AddInvoke(invoke.MethodPointer);
				foreach (Cpp2IlMethodRef reference in types.Context.Binary.ConcreteGenericMethods.TryGetValue(invoke, out List<Cpp2IlMethodRef>? list) ? list : [])
				{
					AddInvoke(reference.GenericVariantPtr);
				}
			}
		}
	}

	private void AddInvoke(ulong address)
	{
		if (address != 0)
		{
			machine.Replace(address, new NativeFunction("Invoke of a delegate", m =>
			{
				return border.RunDelegate(true);
			}));
		}
	}

	private void AddExports()
	{
		Add("il2cpp_object_new", m => structures.NewObject(structures.GetType(m.GetArgument(0))));
		Add("il2cpp_array_new", m => NewArray(types.GetArray(structures.GetType(m.GetArgument(0))), m.GetArgument(1)));
		Add("il2cpp_array_new_specific", m => NewArray(structures.GetType(m.GetArgument(0)), m.GetArgument(1)));
		Add("il2cpp_array_new_full", m =>
		{
			WitnessType type = structures.GetType(m.GetArgument(0));
			return structures.NewArray(type, [.. Enumerable.Range(0, type.Number).Select(i => unchecked((long)memory.ReadNumber(m.GetArgument(1) + (uint)(i * sizeof(ulong)), sizeof(ulong)))).Select(l => l >= 0 ? l : throw new ManagedException(structures.NewException("OverflowException")))]);
		});
		Add("il2cpp_value_box", m => structures.Box(structures.GetType(m.GetArgument(0)), m.GetArgument(1)));
		Add("il2cpp_runtime_class_init", m =>
		{
			structures.Construct(structures.GetType(m.GetArgument(0)));
			return 0;
		});
		Add("il2cpp_runtime_object_init", InitializeObject);
		Add("il2cpp_class_get_method_from_name", m => types.FindMethod(structures.GetType(m.GetArgument(0)), ReadText(m.GetArgument(1)), (int)m.GetArgument(2)) is { } method ? structures.GetMethodInfo(method) : 0);
		Add("il2cpp_runtime_invoke", m =>
		{
			WitnessMethod method = GetMethod(m.GetArgument(0));
			// The runtime does that for its own exceptions, whose text does not matter here.
			return method.Name == ".ctor" && method.Owner.Extends(types.FindLibraryType("System.Exception")) ? 0UL : throw new NotPossibleException("a call through the runtime", method.ToString());
		});
		Add("il2cpp_raise_exception", m => throw ManagedException.Create(m.GetArgument(0)));
		Add("il2cpp_resolve_icall", m => border.GetFunction(ReadText(m.GetArgument(0))));
		Add("il2cpp_class_is_assignable_from", m => structures.IsAssignable(structures.GetType(m.GetArgument(1)), structures.GetType(m.GetArgument(0))) ? 1UL : 0);
		Add("il2cpp_object_isinst", m => m.GetArgument(0) is var address && address != 0 && structures.IsAssignable(structures.GetObjectType(memory, address), structures.GetType(m.GetArgument(1))) ? address : 0);
		Add("il2cpp_type_get_object", m => structures.GetTypeObject(structures.GetTypeOfInfo(m.GetArgument(0))));
		Add("il2cpp_class_from_type", m => structures.GetClass(structures.GetTypeOfInfo(m.GetArgument(0))));
		Add("il2cpp_class_from_il2cpp_type", m => structures.GetClass(structures.GetTypeOfInfo(m.GetArgument(0))));
		Add("il2cpp_class_from_name", m => structures.GetClass(types.FindLibraryType($"{ReadText(m.GetArgument(1))}.{ReadText(m.GetArgument(2))}")));
		Add("il2cpp_array_class_get", m => structures.GetClass(types.GetArray(structures.GetType(m.GetArgument(0)), Math.Max((int)m.GetArgument(1), 1))));
		Add("il2cpp_string_new", m => structures.NewText(ReadText(m.GetArgument(0))));
		Add("il2cpp_string_new_wrapper", m => structures.NewText(ReadText(m.GetArgument(0))));
		Add("il2cpp_object_get_virtual_method", m => structures.GetMethodInfo(structures.FindImplementation(structures.GetObjectType(memory, m.GetArgument(0)), GetMethod(m.GetArgument(1)))));
		// Nobody else runs here, so a lock is always free.
		Add("il2cpp_monitor_enter", _ => 0);
		Add("il2cpp_monitor_exit", _ => 0);
	}

	private void AddImports()
	{
		Dictionary<string, Func<EmulatedMachine, ulong>> functions = new(StringComparer.Ordinal)
		{
			["GetProcessHeap"] = _ => 1,
			["HeapAlloc"] = m => structures.Allocate(checked((int)m.GetArgument(2))),
			["HeapFree"] = _ => 1,
			["EnterCriticalSection"] = _ => 0,
			["LeaveCriticalSection"] = _ => 0,
			["AcquireSRWLockExclusive"] = _ => 0,
			["ReleaseSRWLockExclusive"] = _ => 0,
			["AcquireSRWLockShared"] = _ => 0,
			["ReleaseSRWLockShared"] = _ => 0,
			["GetLastError"] = _ => 0,
			["SetLastError"] = _ => 0,
			["WakeAllConditionVariable"] = _ => 0,
			["RtlPcToFileHeader"] = m =>
			{
				memory.WriteNumber(m.GetArgument(1), sizeof(ulong), machine.Image.Start);
				return machine.Image.Start;
			},
			["RaiseException"] = Raise,
		};
		foreach ((ulong address, string name) in machine.Image.Imports)
		{
			if (functions.TryGetValue(name[(name.IndexOf('!', StringComparison.Ordinal) + 1)..], out Func<EmulatedMachine, ulong>? work))
			{
				machine.Replace(memory.ReadNumber(address, sizeof(ulong)), NativeFunction.Create(name, work));
			}
		}
	}

	/// <summary>
	/// Replaces the function behind one that others can use. That one often only calls it.
	/// </summary>
	private void Add(string name, Func<EmulatedMachine, ulong> work)
	{
		if (!machine.Image.Exports.TryGetValue(name, out ulong address))
		{
			return;
		}
		NativeFunction function = NativeFunction.Create(name, work);
		machine.Replace(address, function);
		ulong? target = FindTarget(address);
		while (target is { } next && machine.FindFunction(next) is null)
		{
			machine.Replace(next, function);
			// That one can pass the arguments on to a third one.
			target = OnlyJumps(next) ? FindTarget(next) : null;
		}
	}

	/// <summary>
	/// Whether a function does nothing but jump to another one, maybe with one more argument that is zero.
	/// </summary>
	private bool OnlyJumps(ulong address)
	{
		const int MaximumCount = 3;
		foreach (Instruction instruction in ReadFunction(address).Take(MaximumCount))
		{
			if (instruction.Mnemonic is Mnemonic.Jmp)
			{
				return true;
			}
			if (instruction.Mnemonic is not Mnemonic.Xor || instruction.Op0Register != instruction.Op1Register)
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// Replaces a function that does nothing but throw an exception of the class library with a text that is hard to make.
	/// </summary>
	/// <remarks>
	/// Such a function has no jumps and never returns, and the only name of an exception that it and the functions behind it mention is the one that it throws.
	/// </remarks>
	/// <returns>False if the function can do something else.</returns>
	public bool TryReplaceThrow(ulong address)
	{
		if (address == 0 || machine.FindFunction(address) is not null || FindThrownException(address) is not { } name)
		{
			return false;
		}
		machine.Replace(address, NativeFunction.Create($"throw {name}", _ => throw new ManagedException(structures.NewException(name))));
		ThrowFunctions.Add((address, name));
		return true;
	}

	/// <summary>
	/// The functions that only throw an exception, each with the name of the exception.
	/// </summary>
	public List<(ulong Address, string Name)> ThrowFunctions { get; } = [];

	private string? FindThrownException(ulong address)
	{
		const int MaximumDepth = 4;
		HashSet<string> names = new(StringComparer.Ordinal);
		HashSet<ulong> known = [address];
		List<ulong> level = [address];
		for (int depth = 0; depth < MaximumDepth && level.Count > 0; depth++)
		{
			List<ulong> next = [];
			foreach (ulong function in level)
			{
				bool goesOn = false;
				foreach (Instruction instruction in ReadFunction(function))
				{
					// A jump out of the function returns, too, as soon as the other function does.
					goesOn |= instruction.FlowControl is FlowControl.Return or FlowControl.IndirectBranch or FlowControl.ConditionalBranch
						|| instruction.FlowControl is FlowControl.UnconditionalBranch && level.Count == 1 && depth == 0 && instruction.IP != address;
					if (instruction.Mnemonic is Mnemonic.Lea && instruction.IsIPRelativeMemoryOperand && ReadName(instruction.IPRelativeMemoryAddress) is { } name)
					{
						names.Add(name);
					}
					if (instruction.Mnemonic is Mnemonic.Call or Mnemonic.Jmp && instruction.Op0Kind is OpKind.NearBranch64 && machine.Image.IsCode(instruction.NearBranchTarget) && known.Add(instruction.NearBranchTarget))
					{
						next.Add(instruction.NearBranchTarget);
					}
				}
				if (depth == 0 && goesOn)
				{
					return null;
				}
			}
			if (names.Count > 0)
			{
				break;
			}
			level = next;
		}
		return names.Count == 1 ? names.Single() : null;
	}

	private string? ReadName(ulong address)
	{
		const int MaximumLength = 60;
		if (!memory.Contains(address, MaximumLength) || machine.Image.IsCode(address))
		{
			return null;
		}
		ReadOnlySpan<byte> bytes = memory.GetBytes(address, MaximumLength);
		int end = bytes.IndexOf((byte)0);
		string text = end > 0 ? Encoding.ASCII.GetString(bytes[..end]) : "";
		return text.EndsWith("Exception", StringComparison.Ordinal) && text.All(char.IsAsciiLetterOrDigit) ? text : null;
	}

	/// <summary>
	/// The instructions of a function that the file describes, or those up to the first jump.
	/// </summary>
	private IEnumerable<Instruction> ReadFunction(ulong address)
	{
		const int MaximumCount = 400;
		ulong end = machine.Image.FindUnwindEntry(address) is { } entry ? machine.Image.Start + (uint)entry.End : address + MaximumGlue * 4;
		int offset = (int)(address - machine.Image.Start);
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(machine.Image.Bytes, offset, Math.Min((int)(end - address) + 16, machine.Image.Bytes.Length - offset)), address);
		for (int i = 0; i < MaximumCount && decoder.IP < end; i++)
		{
			Instruction instruction = decoder.Decode();
			if (instruction.IsInvalid)
			{
				yield break;
			}
			yield return instruction;
		}
	}

	private ulong? FindTarget(ulong address)
	{
		if (!machine.Image.IsCode(address))
		{
			return null;
		}
		int offset = (int)(address - machine.Image.Start);
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(machine.Image.Bytes, offset, MaximumGlue * 15), address);
		for (int i = 0; i < MaximumGlue; i++)
		{
			decoder.Decode(out Instruction instruction);
			if (instruction.Mnemonic is Mnemonic.Call or Mnemonic.Jmp && instruction.Op0Kind is OpKind.NearBranch64)
			{
				return instruction.NearBranchTarget;
			}
			if (instruction.FlowControl is not FlowControl.Next)
			{
				return null;
			}
		}
		return null;
	}

	/// <summary>
	/// Finds the function that puts the addresses of classes, methods and strings into the variables of the code. It is the one that the code
	/// calls most often with such a variable, or with the number of a list of them.
	/// </summary>
	private void AddMetadataFunction()
	{
		bool hasLists = types.Context.Metadata.MetadataVersion < 27;
		Dictionary<ulong, int> counts = [];
		List<(ulong Variable, ulong Function)> uses = [];
		byte[] bytes = machine.Image.Bytes;
		int end = (int)(machine.Image.EndOfCode - machine.Image.Start) - 32;
		for (int i = (int)(machine.Image.StartOfCode - machine.Image.Start); i < end; i++)
		{
			int call;
			if (hasLists)
			{
				// mov ecx, number or mov ecx, [number]; call; mov byte [done], 1
				call = bytes[i] == 0xB9 ? i + 5 : bytes[i] == 0x8B && bytes[i + 1] == 0x0D ? i + 6 : 0;
				if (call == 0 || bytes[call] != 0xE8 || bytes[call + 5] != 0xC6 || bytes[call + 6] != 0x05 || bytes[call + 11] != 1)
				{
					continue;
				}
			}
			else
			{
				// lea rcx, [variable]; call
				call = i + 7;
				if (bytes[i] != 0x48 || bytes[i + 1] != 0x8D || bytes[i + 2] != 0x0D || bytes[call] != 0xE8)
				{
					continue;
				}
				ulong variable = machine.Image.Start + (ulong)(call + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i + 3)));
				if (!memory.Contains(variable, 8) || machine.Image.IsCode(variable) || (memory.ReadNumber(variable, 8) & 1) == 0)
				{
					continue;
				}
			}
			ulong target = unchecked(machine.Image.Start + (ulong)(long)(call + 5 + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(call + 1))));
			if (machine.Image.IsCode(target))
			{
				counts[target] = counts.GetValueOrDefault(target) + 1;
				if (!hasLists)
				{
					uses.Add((unchecked(machine.Image.Start + (ulong)(long)(call + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i + 3)))), target));
				}
			}
		}
		if (counts.Count == 0)
		{
			throw new InvalidDataException("There is no function for the metadata.");
		}
		ulong function = counts.MaxBy(c => c.Value).Key;
		NativeFunction replacement = NativeFunction.Create("initialize metadata", m =>
		{
			if (hasLists)
			{
				FillList(unchecked((uint)m.GetArgument(0)));
				return 0;
			}
			return FillVariable(m.GetArgument(0));
		});
		machine.Replace(function, replacement);
		// Other functions for the same thing call the one behind it.
		ulong? inner = FindTarget(function);
		if (inner is { } behind)
		{
			machine.Replace(behind, replacement);
		}
		HashSet<ulong> functions = [.. counts.Keys.Where(f => f == function || inner is not null && (f == inner || FindTarget(f) == inner))];
		HashSet<ulong> variables = [.. uses.Where(u => functions.Contains(u.Function)).Select(u => u.Variable)];
		// Generic methods first look whether the runtime has prepared them, and their variables, too. Here every method is prepared.
		machine.VariableListener = address =>
		{
			if (variables.Contains(address))
			{
				FillVariable(address);
			}
		};
	}

	/// <summary>
	/// Finds the function that gives the static fields of the current thread. It only passes a number from the class on.
	/// </summary>
	private void AddThreadFunction()
	{
		// mov ecx, [rcx + number of the class]; jmp
		byte[] pattern = [0x8B, 0x89, .. BitConverter.GetBytes(structures.Offsets.MethodCount - 12), 0xE9];
		foreach (ulong address in FindCode(pattern))
		{
			machine.Replace(address, NativeFunction.Create("static fields of the thread", m => structures.GetThreadStatics(structures.GetType(m.GetArgument(0)))));
		}
	}

	/// <summary>
	/// Finds the function that looks for the methods of an interface after a simple search has not found them.
	/// </summary>
	/// <remarks>
	/// It gets a class, an interface and the number of a method, first looks whether the interface is generic, and gives a place in the table of the class. No
	/// other function works with all these parts of a class.
	/// </remarks>
	private void AddInterfaceFunctions()
	{
		RuntimeOffsets offsets = structures.Offsets;
		// cmp qword [rdx + 60h], 0
		foreach (ulong address in FindCode([0x48, 0x83, 0x7A, 0x60, 0x00]).ToArray())
		{
			if (machine.Image.FindFunctionStart(address) is not { } start || machine.FindFunction(start) is not null)
			{
				continue;
			}
			ulong[] distances = [.. ReadFunction(start).Where(i => i.MemoryBase is not Register.None && !i.IsIPRelativeMemoryOperand).Select(i => i.MemoryDisplacement64)];
			if (distances.Contains(0xB0UL) && distances.Contains((ulong)offsets.MethodCount + 14) && distances.Contains((ulong)offsets.ClassSize))
			{
				machine.Replace(start, NativeFunction.Create("methods of an interface", m => structures.FindInvokeData(structures.GetType(m.GetArgument(0)), structures.GetType(m.GetArgument(1)), (int)(m.GetArgument(2) & 0xFFFF))));
				InterfaceFunctions.Add(start);
			}
		}
	}

	/// <summary>
	/// The functions that look for the methods of an interface.
	/// </summary>
	public List<ulong> InterfaceFunctions { get; } = [];

	private IEnumerable<ulong> FindCode(byte[] pattern)
	{
		int start = (int)(machine.Image.StartOfCode - machine.Image.Start);
		int end = (int)(machine.Image.EndOfCode - machine.Image.Start);
		while (machine.Image.Bytes.AsSpan(start, end - start).IndexOf(pattern) is >= 0 and int found)
		{
			yield return machine.Image.Start + (uint)(start + found);
			start += found + 1;
		}
	}

	/// <summary>
	/// Fills all variables that one method uses.
	/// </summary>
	private void FillList(uint number)
	{
		Il2CppMetadata metadata = types.Context.Metadata;
		Il2CppMetadataUsageList list = metadata.metadataUsageLists![number];
		for (uint i = 0; i < list.count; i++)
		{
			(uint variable, uint source) = ReadPair(metadata, list.start + i);
			ulong address = types.Context.Binary.GetRawMetadataUsage(variable);
			memory.WriteForever(address, sizeof(ulong), Resolve(MetadataUsage.DecodeMetadataUsage(source, address, types.Context)!));
		}
	}

	private static (uint Variable, uint Source) ReadPair(Il2CppMetadata metadata, uint index)
	{
		const int PairSize = 8;
		Span<byte> bytes = stackalloc byte[PairSize];
		metadata.BaseStream.Position = metadata.metadataHeader.metadataUsagePairs.Offset + index * PairSize;
		metadata.BaseStream.ReadExactly(bytes);
		return (BinaryPrimitives.ReadUInt32LittleEndian(bytes), BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]));
	}

	private ulong FillVariable(ulong address)
	{
		ulong encoded = memory.ReadNumber(address, sizeof(ulong));
		if ((encoded & 1) == 0)
		{
			return encoded;
		}
		ulong value = Resolve(MetadataUsage.DecodeMetadataUsage(encoded, address, types.Context)!);
		memory.WriteForever(address, sizeof(ulong), value);
		return value;
	}

	private ulong Resolve(MetadataUsage usage)
	{
		switch (usage.Type)
		{
			case MetadataUsageType.TypeInfo:
				WitnessType type = types.Get(usage.AsType());
				return structures.GetClass(type);
			case MetadataUsageType.Type:
				return structures.GetTypeInfo(types.Get(usage.AsType()));
			case MetadataUsageType.MethodDef:
				Il2CppMethodDefinition method = usage.AsMethod();
				return structures.GetMethodInfo(types.Get(method, types.Get(method.DeclaringType!, []), []));
			case MetadataUsageType.MethodRef:
				return structures.GetMethodInfo(types.Get(usage.AsGenericMethodRef(), [], []));
			case MetadataUsageType.StringLiteral:
				return structures.GetLiteral(usage.AsLiteral());
			case MetadataUsageType.FieldInfo or MetadataUsageType.FieldRva:
				Il2CppFieldDefinition field = usage.AsField();
				WitnessType owner = types.Get(field.DeclaringType!, []);
				return structures.GetFieldInfo(owner.Fields.First(f => ReferenceEquals(f.Definition, field)));
			default:
				throw new NotPossibleException($"metadata of the kind {usage.Type}");
		}
	}

	private ulong NewArray(WitnessType type, ulong length)
	{
		long count = unchecked((long)length);
		// The code passes a number with 4 bytes, and the upper half can have a sign.
		return count < 0 ? throw new ManagedException(structures.NewException("OverflowException")) : structures.NewArray(type, count);
	}

	private ulong InitializeObject(EmulatedMachine m)
	{
		ulong address = m.GetArgument(0);
		WitnessType type = structures.GetObjectType(memory, address);
		if (!type.Extends(types.FindLibraryType("System.Exception")))
		{
			WitnessMethod constructor = types.FindMethod(type, ".ctor", 0) ?? throw new NotPossibleException("an object without a constructor", type.Name);
			m.Call(constructor.Address, (address, false), (structures.GetMethodInfo(constructor), false));
		}
		return 0;
	}

	/// <summary>
	/// The C++ library throws a structure with the address of the exception object in it.
	/// </summary>
	private ulong Raise(EmulatedMachine m)
	{
		if ((uint)m.GetArgument(0) != CppException)
		{
			throw new NotPossibleException("an exception of another kind", $"{m.GetArgument(0):X}");
		}
		ulong wrapper = memory.ReadNumber(m.GetArgument(3) + sizeof(ulong), sizeof(ulong));
		throw new ManagedException(memory.ReadNumber(wrapper, sizeof(ulong)));
	}

	private WitnessMethod GetMethod(ulong address)
	{
		return structures.FindMethod(address) ?? throw new NotPossibleException("something that should be a method", $"{address:X}");
	}

	private string ReadText(ulong address)
	{
		List<byte> bytes = [];
		for (ulong i = address; memory.ReadNumber(i, 1) is var next && next != 0; i++)
		{
			bytes.Add((byte)next);
		}
		return Encoding.UTF8.GetString([.. bytes]);
	}
}
