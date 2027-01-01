using LibCpp2IL;
using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The structures that the runtime of IL2CPP builds from the metadata, as the machine code expects them in the memory.
/// </summary>
/// <remarks>
/// A part of a structure is written when some code reads it for the first time. If nothing here knows the part, the run ends. So the witness
/// never works with an invented value.
/// </remarks>
internal sealed class RuntimeStructures
{
	private const ulong ClassStart = 0x1100000000;
	private const ulong LibraryStart = 0x1200000000;
	private const ulong HeapStart = 0x1300000000;
	private const ulong StaticStart = 0x1400000000;
	private const int ClassSpace = 192 << 20;
	private const int LibrarySpace = 64 << 20;
	private const int HeapSpace = 8 << 20;
	private const int StaticSpace = 16 << 20;
	private const int InvokeDataSize = 16;
	private const int TypeSize = 16;
	private const int BorderSize = 16;

	// The place in a class that says whether its static constructor has run.
	private const int ConstructorMark = 0xE0;

	private static readonly string[] ListInterfaces = ["IList", "ICollection", "IEnumerable", "IReadOnlyList", "IReadOnlyCollection"];

	private readonly EmulatedMachine machine;
	private readonly EmulatedMemory memory;
	private readonly Dictionary<WitnessType, ulong> classes = [];
	private readonly Dictionary<WitnessMethod, ulong> methodInfos = [];
	private readonly Dictionary<WitnessType, ulong> typeInfos = [];
	private readonly Dictionary<WitnessField, ulong> fieldInfos = [];
	private readonly Dictionary<ulong, object> owners = [];
	private readonly List<ulong> starts = [];
	private readonly Dictionary<WitnessType, ulong> statics = [];
	private readonly Dictionary<WitnessType, ulong> threadStatics = [];
	private readonly List<(ulong Start, WitnessType Type)> staticOwners = [];
	private readonly Dictionary<string, ulong> literals = new(StringComparer.Ordinal);
	private readonly Dictionary<WitnessType, ulong> typeObjects = [];
	private readonly Dictionary<WitnessMethod, ulong> unboxing = [];
	private readonly Dictionary<WitnessType, WitnessMethod?[]> virtualMethods = [];
	private readonly FinishedConstructors constructed = new();
	private readonly Dictionary<WitnessType, string> failedConstructors = [];
	private ulong nextClass = ClassStart + 64;
	private ulong nextLibraryObject = LibraryStart + 64;
	private ulong nextHeapObject = HeapStart + 64;
	private ulong nextStatic = StaticStart + 64;

	/// <summary>
	/// The types of the game.
	/// </summary>
	public WitnessTypes Types { get; }

	/// <summary>
	/// Where things are in the structures of this version.
	/// </summary>
	public RuntimeOffsets Offsets { get; }

	/// <summary>
	/// Whether new objects stay for all later runs. That is only so while the class library prepares itself.
	/// </summary>
	public bool IsPreparing { get; set; }

	/// <summary>
	/// The types whose static fields this run has filled with values.
	/// </summary>
	public HashSet<WitnessType> FilledStatics { get; } = [];

	/// <summary>
	/// Asks for values for the static fields of a type of the game, because the code reads one of them.
	/// </summary>
	public Action<WitnessType>? StaticRequest { get; set; }

	/// <summary>
	/// Whether there is little space left for the descriptions of classes and for what all runs share. Then a new game has to take over.
	/// </summary>
	public bool IsNearlyFull => nextClass > ClassStart + ClassSpace / 4 * 3 || nextLibraryObject > LibraryStart + LibrarySpace / 4 * 3 || nextStatic > StaticStart + StaticSpace / 4 * 3;

	/// <summary>
	/// How many objects the run has made. Two runs that do the same make the same objects.
	/// </summary>
	public ulong NextHeapObject => nextHeapObject;

	/// <param name="machine">The machine.</param>
	/// <param name="types">The types of the game.</param>
	public RuntimeStructures(EmulatedMachine machine, WitnessTypes types)
	{
		this.machine = machine;
		memory = machine.Memory;
		Types = types;
		Offsets = RuntimeOffsets.Get(types.Context.Metadata.MetadataVersion);
		memory.Add("class", ClassStart, new byte[ClassSpace], true).Missing = FillClassPart;
		memory.Add("library", LibraryStart, new byte[LibrarySpace]);
		memory.Add("heap", HeapStart, new byte[HeapSpace]);
		memory.Add("static field", StaticStart, new byte[StaticSpace], true).Missing = FillStatic;
	}

	/// <summary>
	/// Forgets the objects of the last run.
	/// </summary>
	public void Reset()
	{
		nextHeapObject = HeapStart + 64;
		FilledStatics.Clear();
	}

	/// <summary>
	/// Whether an address is one of an object of the current run.
	/// </summary>
	public static bool IsInHeap(ulong address)
	{
		return address is >= HeapStart and < HeapStart + HeapSpace;
	}

	/// <summary>
	/// Whether an address is one of an object that all runs share.
	/// </summary>
	public static bool IsInLibrary(ulong address)
	{
		return address is >= LibraryStart and < LibraryStart + LibrarySpace;
	}

	/// <summary>
	/// Whether a type belongs to the class library or the engine and not to the game.
	/// </summary>
	public static bool IsLibrary(WitnessType type)
	{
		string name = type.AssemblyName ?? "";
		return name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Mono.", StringComparison.Ordinal)
			|| name.StartsWith("UnityEngine", StringComparison.Ordinal) || name.StartsWith("Unity.", StringComparison.Ordinal);
	}

	/// <summary>
	/// The address of the description of a class.
	/// </summary>
	public ulong GetClass(WitnessType type)
	{
		if (!classes.TryGetValue(type, out ulong address))
		{
			if (type.IsPlace || type.IsPointer || type.IsParameter)
			{
				throw new NotPossibleException("the class of a pointer", type.Name);
			}
			int methods = type.IsInterface || type.IsOpen ? 0 : GetVirtualMethods(type).Length;
			address = AddStructure(type, Offsets.ClassSize + methods * InvokeDataSize);
			classes.Add(type, address);
		}
		return address;
	}

	/// <summary>
	/// The type with a description, or null.
	/// </summary>
	public WitnessType? FindType(ulong address)
	{
		return owners.TryGetValue(address, out object? owner) ? owner as WitnessType : null;
	}

	/// <summary>
	/// The type with a description.
	/// </summary>
	public WitnessType GetType(ulong address)
	{
		return FindType(address) ?? throw new NotPossibleException("something that should be a class", $"{address:X}");
	}

	/// <summary>
	/// The type of an object.
	/// </summary>
	public WitnessType GetObjectType(IMemoryReader reader, ulong address)
	{
		return GetType(reader.ReadAddress(address));
	}

	/// <summary>
	/// The address of the description of a method.
	/// </summary>
	public ulong GetMethodInfo(WitnessMethod method)
	{
		if (!methodInfos.TryGetValue(method, out ulong address))
		{
			address = AddStructure(method, Offsets.MethodSize);
			methodInfos.Add(method, address);
		}
		return address;
	}

	/// <summary>
	/// The method with a description, or null.
	/// </summary>
	public WitnessMethod? FindMethod(ulong address)
	{
		return owners.TryGetValue(address, out object? owner) ? owner as WitnessMethod : null;
	}

	/// <summary>
	/// The address of the description of a type as the reflection sees it.
	/// </summary>
	public ulong GetTypeInfo(WitnessType type)
	{
		if (!typeInfos.TryGetValue(type, out ulong address))
		{
			address = AddStructure(new TypeInfo(type), TypeSize);
			typeInfos.Add(type, address);
		}
		return address;
	}

	/// <summary>
	/// The type that the address of a description means, whether the file or the runtime has made it.
	/// </summary>
	public WitnessType GetTypeOfInfo(ulong address)
	{
		if (address is >= ClassStart and < ClassStart + ClassSpace)
		{
			const int TypeOffset = 0x20;
			object owner = FindOwner(address, out int offset);
			// The description of a class has the one of its type in it, and the one of a place with a value of the type.
			return owner switch
			{
				TypeInfo info when offset == 0 => info.Type,
				WitnessType type when offset == TypeOffset => type,
				WitnessType type when offset == TypeOffset + TypeSize => Types.GetPlace(type),
				_ => throw new NotPossibleException("something that should be a type", $"{address:X}"),
			};
		}
		if (memory.Contains(address, TypeSize) && address >= machine.Image.Start && !machine.Image.IsCode(address))
		{
			return Types.Get(Types.Context.Binary.GetIl2CppTypeFromPointer(address));
		}
		throw new NotPossibleException("something that should be a type", $"{address:X}");
	}

	/// <summary>
	/// The address of the description of a field.
	/// </summary>
	public ulong GetFieldInfo(WitnessField field)
	{
		if (!fieldInfos.ContainsKey(field))
		{
			// The runtime keeps those of a type in one list.
			foreach (WitnessField each in field.Owner.Fields)
			{
				fieldInfos.Add(each, AddStructure(each, 0x20));
			}
		}
		return fieldInfos[field];
	}

	/// <summary>
	/// The field with a description, or null.
	/// </summary>
	public WitnessField? FindField(ulong address)
	{
		return owners.TryGetValue(address, out object? owner) ? owner as WitnessField : null;
	}

	/// <summary>
	/// The object for <c>typeof</c>. There is one for each type.
	/// </summary>
	public ulong GetTypeObject(WitnessType type)
	{
		if (!typeObjects.TryGetValue(type, out ulong address))
		{
			WitnessType runtimeType = Types.FindLibraryType(Types.Find("mscorlib", "System.RuntimeType") is not null ? "System.RuntimeType" : "System.MonoType");
			address = AllocateLibraryObject(runtimeType.InstanceSize);
			memory.WriteForever(address, sizeof(ulong), GetClass(runtimeType));
			memory.WriteForever(address + WitnessType.HeaderSize, sizeof(ulong), GetTypeInfo(type));
			typeObjects.Add(type, address);
		}
		return address;
	}

	/// <summary>
	/// The type that an object for <c>typeof</c> means.
	/// </summary>
	public WitnessType GetTypeOfObject(IMemoryReader reader, ulong address)
	{
		return GetTypeOfInfo(reader.ReadAddress(address + WitnessType.HeaderSize));
	}

	/// <summary>
	/// The string object for text in the code. The same text is the same object.
	/// </summary>
	public ulong GetLiteral(string text)
	{
		if (!literals.TryGetValue(text, out ulong address))
		{
			byte[] bytes = CreateText(text);
			address = AllocateLibraryObject(bytes.Length);
			memory.WriteForever(address, bytes);
			literals.Add(text, address);
		}
		return address;
	}

	/// <summary>
	/// Makes a string object.
	/// </summary>
	public ulong NewText(string text)
	{
		byte[] bytes = CreateText(text);
		ulong address = Allocate(bytes.Length);
		memory.Write(address, bytes);
		return address;
	}

	/// <summary>
	/// Reads a string object.
	/// </summary>
	public static string ReadText(IMemoryReader reader, ulong address)
	{
		int length = reader.ReadInt32(address + WitnessType.HeaderSize);
		return Encoding.Unicode.GetString(reader.ReadBytes(address + WitnessType.HeaderSize + sizeof(int), length * 2));
	}

	/// <summary>
	/// Makes an object with empty fields.
	/// </summary>
	public ulong NewObject(WitnessType type)
	{
		if (type.IsArray || type == Types.StringType || type.IsOpen)
		{
			throw new NotPossibleException("an object of a type without a fixed size", type.Name);
		}
		ulong address = Allocate(type.InstanceSize);
		memory.WriteNumber(address, sizeof(ulong), GetClass(type));
		return address;
	}

	/// <summary>
	/// Makes an exception of the class library. Its message is empty, because the runtimes do not agree about the text.
	/// </summary>
	public ulong NewException(string name)
	{
		return NewObject(Types.FindLibraryType($"System.{name}"));
	}

	/// <summary>
	/// Makes an array with empty elements.
	/// </summary>
	public ulong NewArray(WitnessType type, long length)
	{
		const int MaximumLength = 1 << 20;
		int size = type.Element!.Size;
		if (length is < 0 or > MaximumLength)
		{
			throw new BudgetException("memory");
		}
		ulong address = Allocate(ArrayHeaderSize + (int)length * size);
		memory.WriteNumber(address, sizeof(ulong), GetClass(type));
		memory.WriteNumber(address + ArrayHeaderSize - sizeof(ulong), sizeof(ulong), (ulong)length);
		return address;
	}

	/// <summary>
	/// Makes an array with one or more dimensions.
	/// </summary>
	public ulong NewArray(WitnessType type, long[] lengths)
	{
		long count = 1;
		foreach (long length in lengths)
		{
			count = length <= int.MaxValue && count <= int.MaxValue ? count * length : throw new BudgetException("memory");
		}
		ulong address = NewArray(type, count);
		if (type.Number > 1)
		{
			ulong borders = Allocate(lengths.Length * BorderSize);
			for (int i = 0; i < lengths.Length; i++)
			{
				memory.WriteNumber(borders + (uint)(i * BorderSize), sizeof(ulong), (ulong)lengths[i]);
			}
			memory.WriteNumber(address + WitnessType.HeaderSize, sizeof(ulong), borders);
		}
		return address;
	}

	/// <summary>
	/// The number of elements in each dimension of an array.
	/// </summary>
	public static int[] ReadLengths(IMemoryReader reader, ulong address, int rank)
	{
		if (rank == 1)
		{
			return [ReadLength(reader, address)];
		}
		ulong borders = reader.ReadAddress(address + WitnessType.HeaderSize);
		return [.. Enumerable.Range(0, rank).Select(i => reader.ReadInt32(borders + (uint)(i * BorderSize)))];
	}

	/// <summary>
	/// The bytes in front of the elements of an array: class, lock, borders and length.
	/// </summary>
	public const int ArrayHeaderSize = 32;

	/// <summary>
	/// The number of elements of an array.
	/// </summary>
	public static int ReadLength(IMemoryReader reader, ulong address)
	{
		return reader.ReadInt32(address + ArrayHeaderSize - sizeof(ulong));
	}

	/// <summary>
	/// Puts a value into an object.
	/// </summary>
	/// <param name="type">The type of the value.</param>
	/// <param name="value">The address of the value.</param>
	/// <returns>The address of the object, or 0 for an empty <see cref="Nullable{T}"/>.</returns>
	public ulong Box(WitnessType type, ulong value)
	{
		if (!type.IsValueType)
		{
			return memory.ReadNumber(value, sizeof(ulong));
		}
		if (type.IsNullable)
		{
			WitnessField hasValue = type.Fields.First(f => !f.IsStatic && f.Type.Kind is Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN);
			WitnessField content = type.Fields.First(f => !f.IsStatic && f != hasValue);
			return memory.ReadNumber(value + (uint)hasValue.Offset, 1) == 0 ? 0 : Box(content.Type, value + (uint)content.Offset);
		}
		ulong address = NewObject(type);
		memory.Write(address + WitnessType.HeaderSize, memory.ReadBytes(value, type.Size));
		return address;
	}

	/// <summary>
	/// Takes memory for an object.
	/// </summary>
	public ulong Allocate(int size)
	{
		if (IsPreparing)
		{
			return AllocateLibraryObject(size);
		}
		ulong address = nextHeapObject;
		nextHeapObject += (ulong)(size + 15 & ~15);
		return nextHeapObject < HeapStart + HeapSpace ? address : throw new BudgetException("memory");
	}

	/// <summary>
	/// Whether an object of a type can be used as another type.
	/// </summary>
	public bool IsAssignable(WitnessType from, WitnessType to)
	{
		if (from == to || to == Types.ObjectType && !from.IsInterface || to == Types.ObjectType)
		{
			return true;
		}
		if (from.IsOpen || to.IsOpen)
		{
			throw new NotPossibleException("a question about an open type", $"{from} as {to}");
		}
		if (to.IsNullable)
		{
			return from == to.Arguments[0];
		}
		if (from.IsArray)
		{
			if (to.IsArray)
			{
				return from.Number == to.Number && (from.Kind == to.Kind) && IsElementAssignable(from.Element!, to.Element!);
			}
			if (to.IsInterface && to.Arguments.Length == 1 && from.Number == 1)
			{
				// An array implements the interfaces for lists of all types that its elements can be used as.
				return to.Definition!.Name is "IList`1" or "ICollection`1" or "IEnumerable`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1" && IsElementAssignable(from.Element!, to.Arguments[0]);
			}
			return IsAssignable(Types.ArrayBase, to);
		}
		if (to.IsInterface)
		{
			return from.GetAllInterfaces().Append(from).Any(i => i == to || IsVariant(i, to));
		}
		return from.Extends(to) || IsVariant(from, to);
	}

	/// <summary>
	/// The virtual methods of a class in the order of the runtime. A method that nobody can call is null.
	/// </summary>
	public WitnessMethod?[] GetVirtualMethods(WitnessType type)
	{
		if (!virtualMethods.TryGetValue(type, out WitnessMethod?[]? result))
		{
			result = type.IsArray ? [.. GetVirtualMethods(type.Parent!), .. GetListMethods(type)] : [.. (type.Definition!.VTable ?? []).Select(u => ReadVirtualMethod(type, u))];
			virtualMethods.Add(type, result);
		}
		return result;
	}

	/// <summary>
	/// The method that runs when a virtual one is called on an object.
	/// </summary>
	public WitnessMethod FindImplementation(WitnessType type, WitnessMethod method)
	{
		int slot = method.Definition.slot;
		if (method.Owner.IsInterface)
		{
			slot += FindInterface(type, method.Owner) ?? throw new NotPossibleException("an interface that the object does not have", $"{type} as {method.Owner}");
		}
		WitnessMethod result = GetVirtualMethods(type)[slot] ?? throw new NotPossibleException("a virtual method without code", $"{method} of {type}");
		return method.Arguments.Length == 0 ? result : Types.Get(result.Definition, result.Owner, method.Arguments);
	}

	/// <summary>
	/// Where the methods of an interface start in the table of a class, or null.
	/// </summary>
	public int? FindInterface(WitnessType type, WitnessType wanted)
	{
		(WitnessType Interface, int Offset)[] all = [.. GetInterfaceOffsets(type)];
		foreach ((WitnessType candidate, int offset) in all)
		{
			if (candidate == wanted)
			{
				return offset;
			}
		}
		foreach ((WitnessType candidate, int offset) in all)
		{
			if (IsVariant(candidate, wanted))
			{
				return offset;
			}
		}
		return null;
	}

	/// <summary>
	/// The address where the static fields of a type start.
	/// </summary>
	public ulong GetStatics(WitnessType type)
	{
		if (!statics.TryGetValue(type, out ulong address))
		{
			int size = type.Fields.Where(f => f.IsStatic && !f.IsConstant && !f.IsOfThread).Select(f => f.Offset + f.Type.Size).DefaultIfEmpty(0).Max();
			address = nextStatic;
			nextStatic += (ulong)(size + 31 & ~15);
			if (nextStatic >= StaticStart + StaticSpace)
			{
				throw new BudgetException("memory for static fields");
			}
			statics.Add(type, address);
			staticOwners.Add((address, type));
		}
		return address;
	}

	/// <summary>
	/// The address where the static fields of a type for the only thread start. They are empty at the start of each run.
	/// </summary>
	public ulong GetThreadStatics(WitnessType type)
	{
		if (!threadStatics.TryGetValue(type, out ulong address))
		{
			int size = type.Fields.Where(f => f.IsOfThread).Select(f => GetThreadOffset(f) + f.Type.Size).DefaultIfEmpty(0).Max();
			address = nextStatic;
			nextStatic += (ulong)(size + 31 & ~15);
			memory.WriteForever(address, new byte[size]);
			threadStatics.Add(type, address);
		}
		return address;
	}

	/// <summary>
	/// Where a field of a thread is. The highest bit only marks it.
	/// </summary>
	public static int GetThreadOffset(WitnessField field)
	{
		return field.Offset == -1 ? throw new NotPossibleException("a field of a thread in a generic type", field.Name) : field.Offset & int.MaxValue;
	}

	/// <summary>
	/// The place in the table of a class for a method of an interface, or 0 if the class does not have the interface.
	/// </summary>
	public ulong FindInvokeData(WitnessType type, WitnessType wanted, int slot)
	{
		return FindInterface(type, wanted) is { } offset ? GetClass(type) + (uint)(Offsets.ClassSize + (offset + slot) * InvokeDataSize) : 0;
	}

	/// <summary>
	/// Makes sure that the static constructor of a type of the class library has run. The game's own never run: their fields get values like those of objects.
	/// </summary>
	public void Construct(WitnessType type)
	{
		if (!NeedsConstructor(type) || constructed.Contains(type))
		{
			return;
		}
		if (failedConstructors.TryGetValue(type, out string? reason))
		{
			throw new NotPossibleException($"static constructor of {type}: {reason}");
		}
		if (IsPreparing)
		{
			RunConstructor(type);
			return;
		}
		throw new RestartException($"static constructor of {type}", () => RunConstructor(type));
	}

	/// <summary>
	/// Whether a type has a static constructor that the witness runs.
	/// </summary>
	public static bool NeedsConstructor(WitnessType type)
	{
		return IsLibrary(type) && type.Definition is { HasCctor: true };
	}

	private void RunConstructor(WitnessType type)
	{
		int first = constructed.Start(type);
		bool wasPreparing = IsPreparing;
		IsPreparing = true;
		ulong start = GetStatics(type);
		foreach (WitnessField field in type.Fields.Where(f => f.IsStatic && !f.IsConstant && !f.IsOfThread))
		{
			memory.WriteForever(start + (uint)field.Offset, new byte[field.Type.Size]);
		}
		long budget = machine.Budget;
		// This can happen in the middle of an instruction that reads whether the class is ready.
		ProcessorState state = machine.Processor.Save();
		machine.Budget = 3_000_000;
		try
		{
			WitnessMethod constructor = Types.FindMethod(type, ".cctor", 0) ?? throw new NotPossibleException("no code for it");
			machine.Call(constructor.Address, (GetMethodInfo(constructor), false));
			if (!wasPreparing)
			{
				memory.Keep();
			}
		}
		catch (Exception exception) when (exception is NotPossibleException or ManagedException or BudgetException or BadAddressException)
		{
			// Those that this one has started are gone, too, when the memory goes back. Only their classes would still say that they are ready.
			foreach (WitnessType lost in constructed.Undo(first))
			{
				memory.WriteForever(GetClass(lost) + ConstructorMark, sizeof(uint), 0);
			}
			failedConstructors[type] = exception is NotPossibleException impossible ? impossible.Reason : exception is BadAddressException bad ? $"{bad.Message}, used at {bad.Position:X}" : exception is ManagedException thrown ? GetObjectType(memory, thrown.Address).Name : exception.Message;
			if (wasPreparing)
			{
				throw new NotPossibleException($"static constructor of {type}: {failedConstructors[type]}");
			}
			memory.Restore();
		}
		finally
		{
			IsPreparing = wasPreparing;
			machine.Budget = budget;
			machine.Processor.Load(state);
		}
	}

	private ulong AllocateLibraryObject(int size)
	{
		ulong address = nextLibraryObject;
		nextLibraryObject += (ulong)(size + 15 & ~15);
		return nextLibraryObject < LibraryStart + LibrarySpace ? address : throw new BudgetException("memory for the class library");
	}

	private byte[] CreateText(string text)
	{
		byte[] result = new byte[WitnessType.HeaderSize + sizeof(int) + (text.Length + 1) * 2];
		BitConverter.TryWriteBytes(result, GetClass(Types.StringType));
		BitConverter.TryWriteBytes(result.AsSpan(WitnessType.HeaderSize), text.Length);
		Encoding.Unicode.GetBytes(text, result.AsSpan(WitnessType.HeaderSize + sizeof(int)));
		return result;
	}

	private ulong AddStructure(object owner, int size)
	{
		ulong address = nextClass;
		nextClass += (ulong)(size + 15 & ~15);
		if (nextClass >= ClassStart + ClassSpace)
		{
			throw new BudgetException("memory for classes");
		}
		owners.Add(address, owner);
		starts.Add(address);
		return address;
	}

	private bool IsElementAssignable(WitnessType from, WitnessType to)
	{
		if (from.IsValueType || to.IsValueType)
		{
			// The runtime does not care about the sign of numbers in arrays.
			return from == to || from.IsValueType && to.IsValueType && !from.Underlying.IsStructure && !to.Underlying.IsStructure && !from.Underlying.IsReal && !to.Underlying.IsReal
				&& from.Underlying.Size == to.Underlying.Size && from.Underlying.Kind is not (Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN or Il2CppTypeEnum.IL2CPP_TYPE_CHAR) && to.Underlying.Kind is not (Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN or Il2CppTypeEnum.IL2CPP_TYPE_CHAR);
		}
		return IsAssignable(from, to);
	}

	/// <summary>
	/// Whether two versions of a generic interface or delegate fit together, because their arguments do.
	/// </summary>
	private bool IsVariant(WitnessType from, WitnessType to)
	{
		if (from.Definition is null || from.Definition != to.Definition || from.Arguments.Length == 0)
		{
			return false;
		}
		Il2CppGenericParameter[] parameters = [.. from.Definition.GenericContainer!.GenericParameters];
		for (int i = 0; i < parameters.Length; i++)
		{
			WitnessType a = from.Arguments[i];
			WitnessType b = to.Arguments[i];
			if (a == b)
			{
				continue;
			}
			int variance = parameters[i].flags & 3;
			if (variance == 0 || a.IsValueType || b.IsValueType || !(variance == 1 ? IsAssignable(a, b) : IsAssignable(b, a)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The interfaces for lists that the runtime gives an array with one dimension.
	/// </summary>
	private IEnumerable<WitnessType> GetListInterfaces(WitnessType array)
	{
		return array.Number > 1 || array.Element!.IsPointer ? [] : ListInterfaces.Select(n => Types.Find("mscorlib", $"System.Collections.Generic.{n}`1")).OfType<Il2CppTypeDefinition>().Select(d => Types.Get(d, [array.Element!]));
	}

	/// <summary>
	/// The methods for these interfaces. They are generic methods of the class for all arrays, and their names say to which interface they belong.
	/// </summary>
	private IEnumerable<WitnessMethod?> GetListMethods(WitnessType array)
	{
		Il2CppMethodDefinition[] all = Types.ArrayBase.Definition!.Methods!;
		foreach (WitnessType list in GetListInterfaces(array))
		{
			foreach (Il2CppMethodDefinition method in list.Definition!.Methods!.OrderBy(m => m.slot))
			{
				string name = $"{list.Definition.Name!.Split('`')[0]}_{method.Name}";
				Il2CppMethodDefinition? code = all.FirstOrDefault(m => m.Name == $"InternalArray__{name}") ?? all.FirstOrDefault(m => m.Name == $"InternalArray__{method.Name}");
				yield return code is null ? null : Types.Get(code, Types.ArrayBase, code.GenericContainer is null ? [] : [array.Element!]);
			}
		}
	}

	private WitnessMethod? ReadVirtualMethod(WitnessType type, MetadataUsage? usage)
	{
		if (usage is null || usage.RawValue == 0 || !usage.IsValid)
		{
			return null;
		}
		if (usage.Type is MetadataUsageType.MethodRef)
		{
			return Types.Get(usage.AsGenericMethodRef(), type.Arguments, []);
		}
		Il2CppMethodDefinition method = usage.AsMethod();
		Il2CppTypeDefinition owner = method.DeclaringType!;
		for (WitnessType? current = type; current is not null; current = current.Parent)
		{
			if (current.Definition == owner)
			{
				return Types.Get(method, current, []);
			}
		}
		return null;
	}

	private IEnumerable<(WitnessType Interface, int Offset)> GetInterfaceOffsets(WitnessType type)
	{
		if (type.IsArray)
		{
			int next = GetVirtualMethods(type.Parent!).Length;
			return [.. GetInterfaceOffsets(type.Parent!), .. GetListInterfaces(type).Select(i =>
			{
				int offset = next;
				next += i.Definition!.MethodCount;
				return (i, offset);
			})];
		}
		return type.Definition!.InterfaceOffsets.Select(o => (Types.Bind(Types.Get(o.Type), type.Arguments, []), o.offset));
	}

	private object FindOwner(ulong address, out int offset)
	{
		int index = starts.BinarySearch(address);
		ulong start = starts[index >= 0 ? index : ~index - 1];
		offset = (int)(address - start);
		return owners[start];
	}

	/// <summary>
	/// Writes a part of a structure of the runtime.
	/// </summary>
	private bool FillClassPart(ulong address)
	{
		object owner = FindOwner(address, out int offset);
		ulong start = address - (uint)offset;
		(int Offset, int Size, ulong Value)? part = owner switch
		{
			WitnessType type => FindClassPart(type, start, offset),
			WitnessMethod method => FindMethodPart(method, offset),
			TypeInfo info => FindTypePart(info.Type, offset),
			WitnessField field => FindFieldPart(field, offset),
			_ => null,
		};
		if (part is not { } known)
		{
			string kind = owner switch
			{
				WitnessType => "class",
				WitnessMethod => "method",
				TypeInfo => "type",
				WitnessField => "field",
				ContextList list when offset / 8 < list.Definitions.Length => $"generic list with {list.Definitions[offset / 8].type}",
				_ => "list",
			};
			throw new NotPossibleException($"part {(owner is ContextList ? 0 : offset & ~7):X} of the description of a {kind}", owner.ToString());
		}
		memory.WriteForever(start + (uint)known.Offset, known.Size, known.Value);
		return true;
	}

	private (int Offset, int Size, ulong Value)? FindClassPart(WitnessType type, ulong start, int offset)
	{
		RuntimeOffsets o = Offsets;
		if (offset >= o.ClassSize)
		{
			return FindVirtualPart(type, offset);
		}
		if (offset >= o.InstanceSize)
		{
			return FindClassNumber(type, offset);
		}
		switch (offset & ~7)
		{
			case 0x10 when type.Definition is not null:
				return (0x10, 8, AddName(type.Definition.Name ?? ""));
			case 0x18 when type.Definition is not null:
				return (0x18, 8, AddName(type.Definition.Namespace ?? ""));
			case 0x20 or 0x28:
				return (offset & ~7, 8, GetTypeBits(type, (offset & 8) != 0));
			case 0x40:
				return (0x40, 8, GetClass(type.IsArray ? type.Element! : type.IsNullable ? type.Arguments[0] : type.Underlying));
			case 0x48 when !type.IsArray:
				return (0x48, 8, GetClass(type.IsNullable ? type.Arguments[0] : type.Underlying));
			case 0x50:
				return (0x50, 8, type.Definition?.DeclaringType is { } outer ? GetClass(Types.Get(outer, [])) : 0);
			case 0x58:
				return (0x58, 8, type.Parent is { } parent ? GetClass(parent) : 0);
			case 0x60 when type.Arguments.Length == 0:
				return (0x60, 8, 0);
			case 0x78:
				return (0x78, 8, start);
			case 0x80 when type.Fields.Length > 0:
				return (0x80, 8, GetFieldInfo(type.Fields[0]));
			case 0xB0:
				return (0xB0, 8, AddInterfaces(type));
			case 0xB8:
				return (0xB8, 8, type.Fields.Any(f => f.IsStatic && !f.IsConstant && !f.IsOfThread) ? GetStatics(type) : 0);
			case 0xC0:
				return (0xC0, 8, type.Arguments.Length == 0 || type.IsOpen ? 0 : AddContext(type.Definition!.RgctXs, type.Arguments, []));
			case 0xC8:
				return (0xC8, 8, AddBases(type));
			case 0xD8:
				// No error in the static constructor, and nobody is running it.
				return (offset < 0xDC ? 0xD8 : 0xDC, 4, offset < 0xDC ? 0UL : 1);
			case ConstructorMark when offset < ConstructorMark + sizeof(uint):
				return FindConstructorPart(type);
			case 0xE8:
				return (0xE8, 8, 0);
			default:
				return null;
		}
	}

	private (int Offset, int Size, ulong Value)? FindConstructorPart(WitnessType type)
	{
		if (type.Definition is not { HasCctor: true })
		{
			return (ConstructorMark, 4, Offsets.MarksMissingConstructor ? 1UL : 0);
		}
		Construct(type);
		return (ConstructorMark, 4, 1);
	}

	private (int Offset, int Size, ulong Value)? FindClassNumber(WitnessType type, int offset)
	{
		RuntimeOffsets o = Offsets;
		if (offset >= o.Flags && offset < o.Flags + 2)
		{
			int flags = o.ReadyFlags | (type.IsValueType ? o.ValueFlag : 0) | (type.IsEnum ? o.EnumFlag : 0) | (type.IsNullable ? o.NullableFlag : 0)
				| (type.Definition is { HasFinalizer: true } ? o.FinalizerFlag : 0) | (type.Definition is { HasCctor: true } ? o.ConstructorFlag : 0);
			return (o.Flags, 2, (ulong)flags);
		}
		if (offset < o.InstanceSize + 4)
		{
			return (o.InstanceSize, 4, (ulong)(type.IsArray ? ArrayHeaderSize : type.InstanceSize));
		}
		if (offset < o.ActualSize)
		{
			return (o.InstanceSize + 4, 4, (ulong)type.Size);
		}
		if (offset < o.ActualSize + 4)
		{
			return (o.ActualSize, 4, (ulong)(type.IsArray ? ArrayHeaderSize : type.InstanceSize));
		}
		if (offset < o.ActualSize + 8)
		{
			return type.IsArray ? (o.ActualSize + 4, 4, (ulong)type.Element!.Size) : null;
		}
		if (offset >= o.MethodCount - 8 && offset < o.MethodCount)
		{
			return offset < o.MethodCount - 4 ? (o.MethodCount - 8, 4, type.Definition?.Flags ?? 0x2101) : (o.MethodCount - 4, 4, type.Definition?.Token ?? 0);
		}
		if (type.IsArray && offset >= o.MethodCount + 10 && offset < o.MethodCount + 12)
		{
			return (o.MethodCount + 10, 2, (ulong)GetVirtualMethods(type).Length);
		}
		if (type.IsArray && offset >= o.MethodCount + 14 && offset < o.MethodCount + 16)
		{
			return (o.MethodCount + 14, 2, (ulong)GetInterfaceOffsets(type).Count());
		}
		if (type.Definition is { } definition && offset >= o.MethodCount && offset < o.MethodCount + 16)
		{
			int number = (offset - o.MethodCount) / 2;
			ushort[] counts = [definition.MethodCount, definition.PropertyCount, definition.FieldCount, definition.EventCount, definition.NestedTypeCount, definition.VtableCount, definition.InterfacesCount, definition.InterfaceOffsetsCount];
			return (o.MethodCount + number * 2, 2, counts[number]);
		}
		if (offset == o.Depth)
		{
			return (o.Depth, 1, (ulong)CountBases(type));
		}
		return offset == o.Depth + 2 ? (o.Depth + 2, 1, (ulong)(type.IsArray ? type.Number : 0)) : null;
	}

	private (int Offset, int Size, ulong Value)? FindVirtualPart(WitnessType type, int offset)
	{
		int slot = (offset - Offsets.ClassSize) / InvokeDataSize;
		int start = Offsets.ClassSize + slot * InvokeDataSize;
		WitnessMethod?[] methods = GetVirtualMethods(type);
		if (slot >= methods.Length || methods[slot] is not { } method)
		{
			return null;
		}
		return offset < start + 8 ? (start, 8, GetVirtualAddress(method)) : (start + 8, 8, GetMethodInfo(method));
	}

	/// <summary>
	/// The address of the code for a virtual call. It gets an object, and the methods of a structure want the address of the value in it.
	/// </summary>
	public ulong GetVirtualAddress(WitnessMethod method)
	{
		if (method.Address == 0)
		{
			throw new NotPossibleException("a method without machine code", method.ToString());
		}
		if (!method.Owner.IsValueType || method.IsStatic || StartsWithUnboxing(method.Address))
		{
			return method.Address;
		}
		if (!unboxing.TryGetValue(method, out ulong address))
		{
			address = machine.AddFunction(new NativeFunction($"unboxing for {method}", m =>
			{
				CallingConvention.Unbox(m.Processor, CallingConvention.HasResultPlace(method));
				m.Processor.Position = method.Address;
				return FunctionEnd.Jump;
			}));
			unboxing.Add(method, address);
		}
		return address;
	}

	/// <summary>
	/// Whether the code first goes from an object to the value in it. Older versions have the address of such code in their tables.
	/// </summary>
	private bool StartsWithUnboxing(ulong address)
	{
		ReadOnlySpan<byte> code = machine.Image.Bytes.AsSpan((int)(address - machine.Image.Start), 5);
		return code[..4].SequenceEqual<byte>([0x48, 0x83, 0xC1, 0x10]) && code[4] is 0xE9 or 0xEB;
	}

	private (int Offset, int Size, ulong Value)? FindMethodPart(WitnessMethod method, int offset)
	{
		RuntimeOffsets o = Offsets;
		int behind = offset - o.MethodClass;
		if (offset < 8)
		{
			return (0, 8, method.Address != 0 ? method.Address : throw new NotPossibleException("a method without machine code", method.ToString()));
		}
		if (offset < 16 && o.HasVirtualAddress)
		{
			return (8, 8, GetVirtualAddress(method));
		}
		return behind switch
		{
			>= 0 and < 8 => (o.MethodClass, 8, GetClass(method.Owner)),
			>= 8 and < 16 => (o.MethodClass + 8, 8, GetTypeInfo(method.Result)),
			>= 0x18 and < 0x20 when method.Arguments.Length > 0 && !method.Arguments.Any(a => a.IsOpen) => (o.MethodClass + 0x18, 8, AddContext(method.Definition.RgctXs, method.Owner.Arguments, method.Arguments)),
			>= 0x28 and < 0x2C => (o.MethodClass + 0x28, 4, method.Definition.token),
			>= 0x2C and < 0x2E => (o.MethodClass + 0x2C, 2, method.Definition.flags),
			>= 0x2E and < 0x30 => (o.MethodClass + 0x2E, 2, method.Definition.iflags),
			>= 0x30 and < 0x32 => (o.MethodClass + 0x30, 2, method.Definition.slot),
			0x32 => (o.MethodClass + 0x32, 1, method.Definition.parameterCount),
			0x33 => (o.MethodClass + 0x33, 1, method.Owner.Arguments.Length + method.Arguments.Length > 0 ? 2UL : 0),
			_ => null,
		};
	}

	private (int Offset, int Size, ulong Value)? FindTypePart(WitnessType type, int offset)
	{
		return type.Definition is not null && type.Arguments.Length == 0 ? (offset & ~7, 8, GetTypeBits(type, offset >= 8)) : null;
	}

	private ulong GetTypeBits(WitnessType type, bool isSecondHalf)
	{
		if (type.Definition is null || type.Arguments.Length > 0)
		{
			throw new NotPossibleException("the description of a constructed type", type.Name);
		}
		return isSecondHalf ? type.Definition.RawType.Bits : type.Definition.RawType.Datapoint;
	}

	private (int Offset, int Size, ulong Value)? FindFieldPart(WitnessField field, int offset)
	{
		return offset switch
		{
			< 8 => (0, 8, AddName(field.Name)),
			< 0x10 => (8, 8, GetTypeInfo(field.Type)),
			< 0x18 => (0x10, 8, GetClass(field.Owner)),
			>= 0x18 and < 0x1C when !field.IsOfThread => (0x18, 4, (ulong)(field.Offset + (field.Owner.IsValueType && !field.IsStatic ? WitnessType.HeaderSize : 0))),
			>= 0x1C and < 0x20 => (0x1C, 4, field.Definition.token),
			_ => null,
		};
	}

	private static int CountBases(WitnessType type)
	{
		int result = 0;
		for (WitnessType? current = type; current is not null; current = current.Parent)
		{
			result++;
		}
		return result;
	}

	private ulong AddBases(WitnessType type)
	{
		int count = CountBases(type);
		ulong list = AddStructure(new object(), count * 8);
		for (WitnessType? current = type; current is not null; current = current.Parent)
		{
			memory.WriteForever(list + (uint)(--count * 8), 8, GetClass(current));
		}
		return list;
	}

	private ulong AddName(string text)
	{
		byte[] bytes = [.. Encoding.UTF8.GetBytes(text), 0];
		ulong address = AddStructure(new object(), bytes.Length);
		memory.WriteForever(address, bytes);
		return address;
	}

	private ulong AddInterfaces(WitnessType type)
	{
		(WitnessType Interface, int Offset)[] all = [.. GetInterfaceOffsets(type)];
		ulong list = AddStructure(new object(), Math.Max(all.Length, 1) * 16);
		for (int i = 0; i < all.Length; i++)
		{
			memory.WriteForever(list + (uint)(i * 16), 8, GetClass(all[i].Interface));
			memory.WriteForever(list + (uint)(i * 16 + 8), 4, (ulong)all[i].Offset);
		}
		return list;
	}

	/// <summary>
	/// Makes the list with everything that the shared code of a generic type or method needs to know about the arguments.
	/// </summary>
	private ulong AddContext(Il2CppRGCTXDefinition[]? definitions, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		definitions ??= [];
		ulong list = AddStructure(new ContextList(definitions, ofType, ofMethod), Math.Max(definitions.Length, 1) * 8);
		for (int i = 0; i < definitions.Length; i++)
		{
			if (FindContextEntry(definitions[i], ofType, ofMethod) is { } entry)
			{
				memory.WriteForever(list + (uint)(i * 8), 8, entry);
			}
		}
		return list;
	}

	private ulong? FindContextEntry(Il2CppRGCTXDefinition definition, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		switch (definition.type)
		{
			case Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_TYPE:
				return GetTypeInfo(Types.Bind(Types.Get(definition.Type!), ofType, ofMethod));
			case Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_CLASS:
				WitnessType type = Types.Bind(Types.Get(definition.Type!), ofType, ofMethod);
				return type.IsPlace || type.IsPointer ? null : GetClass(type);
			case Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_METHOD:
				Il2CppMethodSpec method = definition.MethodSpec!;
				WitnessType owner = Types.Get(method.MethodDefinition!.DeclaringType!, [.. (method.GenericClassInst?.Types ?? []).Select(t => Types.Bind(Types.Get(t), ofType, ofMethod))]);
				return GetMethodInfo(Types.Get(method.MethodDefinition, owner, [.. (method.GenericMethodInst?.Types ?? []).Select(t => Types.Bind(Types.Get(t), ofType, ofMethod))]));
			case Il2CppRGCTXDataType.IL2CPP_RGCTX_DATA_CONSTRAINED:
				return FindConstrainedMethod(definition, ofType, ofMethod);
			default:
				return null;
		}
	}

	/// <summary>
	/// The method that a call on a value of a parameter means. For a structure it is the one that runs, otherwise the virtual one.
	/// </summary>
	private ulong? FindConstrainedMethod(Il2CppRGCTXDefinition definition, WitnessType[] ofType, WitnessType[] ofMethod)
	{
		MetadataUsage usage = MetadataUsage.DecodeMetadataUsage(unchecked((uint)definition.MethodIndex), 0, Types.Context)!;
		WitnessMethod method;
		if (usage.Type is MetadataUsageType.MethodDef)
		{
			Il2CppMethodDefinition plain = usage.AsMethod();
			method = Types.Get(plain, Types.Get(plain.DeclaringType!, []), []);
		}
		else if (usage.Type is MetadataUsageType.MethodRef)
		{
			method = Types.Get(usage.AsGenericMethodRef(), ofType, ofMethod);
		}
		else
		{
			return null;
		}
		WitnessType type = Types.Bind(Types.Get(Types.Context.Binary.AllTypes[definition.TypeIndex]), ofType, ofMethod);
		return GetMethodInfo(type.IsValueType && method.IsVirtual ? FindImplementation(type, method) : method);
	}

	private bool FillStatic(ulong address)
	{
		int index = staticOwners.FindLastIndex(s => s.Start <= address);
		if (index < 0)
		{
			return false;
		}
		WitnessType type = staticOwners[index].Type;
		if (IsLibrary(type))
		{
			if (type.Definition is { HasCctor: true })
			{
				Construct(type);
				return true;
			}
			// Nobody has written to these fields yet.
			foreach (WitnessField field in type.Fields.Where(f => f.IsStatic && !f.IsConstant && !f.IsOfThread))
			{
				memory.WriteForever(staticOwners[index].Start + (uint)field.Offset, new byte[field.Type.Size]);
			}
			return true;
		}
		if (FilledStatics.Contains(type))
		{
			throw new NotPossibleException("a static field without a value", type.Name);
		}
		throw new RestartException($"static fields of {type}", () => StaticRequest?.Invoke(type));
	}

	/// <summary>
	/// Marks the description of a type, because the address alone would look like the one of a class.
	/// </summary>
	private sealed record TypeInfo(WitnessType Type);

	/// <summary>
	/// The list that belongs to the arguments of a generic type or method.
	/// </summary>
	private sealed record ContextList(Il2CppRGCTXDefinition[] Definitions, WitnessType[] OfType, WitnessType[] OfMethod);
}
