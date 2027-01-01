using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Objects, arguments and static fields with random values, in the memory of the emulated process. The same seed always makes the same ones.
/// </summary>
/// <remarks>
/// One object is often used in several places, because code can only be wrong about that if two references name the same object.
/// </remarks>
internal sealed class WitnessWorld
{
	private const int MaximumDepth = 4;
	private const int MaximumObjects = 60;
	private const int MaximumCandidates = 400;

	private static readonly long[] Numbers = [0, 1, -1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 31, 32, 33, 60, 63, 64, 65, 97, 100, 122, 127, 128, 200, 255, 256, -2, -3, -5, -7, -128, 32767, -32768, 65535, 65536, int.MaxValue, int.MinValue, uint.MaxValue, long.MaxValue, long.MinValue];
	private static readonly double[] RealNumbers = [0, -0.0, 1, -1, 0.5, 2, 3, 4, 1.5, -2.5, 0.1, 100, 180, 360, -200, 1e-7, 1e10, 3e38, 1e-40, double.NaN, double.PositiveInfinity, double.NegativeInfinity];
	private static readonly string[] Texts = ["", "a", "b", "red", "green", "blue", "alpha", "door", "find", "42", "-7", "text", "abc def"];

	private readonly RuntimeStructures structures;
	private readonly EmulatedMemory memory;
	private readonly EngineBorder border;
	private readonly WitnessHints hints;
	private readonly Random random;
	private readonly bool isFull;
	private readonly bool hasMissingNumbers;
	private readonly List<(ulong Address, WitnessType Type)> pool = [];
	private readonly List<(ulong Address, WitnessType Type)> places = [];
	private readonly Dictionary<WitnessType, List<byte[]>> values = [];

	private WitnessTypes Types => structures.Types;

	/// <param name="structures">The structures of the runtime.</param>
	/// <param name="memory">The memory.</param>
	/// <param name="border">Makes delegates that nobody has written.</param>
	/// <param name="hints">The constants of the method.</param>
	/// <param name="seed">Decides about all values.</param>
	/// <param name="isFull">Whether hardly anything is null, for methods that do not get far otherwise.</param>
	public WitnessWorld(RuntimeStructures structures, EmulatedMemory memory, EngineBorder border, WitnessHints hints, int seed, bool isFull)
	{
		this.isFull = isFull;
		// Every condition has a side for NaN, and it is easy to get wrong. A few runs have it in many places.
		hasMissingNumbers = seed % 4 == 3;
		this.structures = structures;
		this.memory = memory;
		this.border = border;
		this.hints = hints;
		random = new Random(seed);
	}

	/// <summary>
	/// Fills the static fields of a type.
	/// </summary>
	public void FillStatics(WitnessType type)
	{
		ulong start = structures.GetStatics(type);
		structures.FilledStatics.Add(type);
		foreach (WitnessField field in type.Fields.Where(f => f.IsStatic && !f.IsConstant && !f.IsOfThread))
		{
			Fill(start + (uint)field.Offset, field, 1);
		}
	}

	/// <summary>
	/// Makes the object that a method runs on. A constructor gets an empty one.
	/// </summary>
	/// <returns>The object, or the address of the value for a structure.</returns>
	public NativeValue CreateTarget(WitnessMethod method)
	{
		WitnessType type = method.Owner;
		bool isEmpty = method.Name == ".ctor";
		if (type.IsValueType)
		{
			ulong address = structures.Allocate(Math.Max(type.Size, 1));
			memory.Write(address, isEmpty ? new byte[type.Size] : CreateBytes(type, 0));
			places.Add((address, type));
			return NativeValue.OfAddress(address);
		}
		if (type.Definition is { IsAbstract: true })
		{
			// Without a class that extends it, the object is one of the type itself. Only its virtual methods are missing then.
			type = FindCandidate(type) ?? type;
		}
		return NativeValue.OfAddress(CreateObject(type, 0, !isEmpty));
	}

	/// <summary>
	/// Makes an argument.
	/// </summary>
	public NativeValue CreateArgument(WitnessType type)
	{
		if (!type.IsPlace)
		{
			return NativeValue.Read(type, CreateBytes(type, 1));
		}
		WitnessType element = type.Element!;
		int choice = random.Next(6);
		(ulong Address, WitnessType Type)[] known = choice switch
		{
			0 or 1 => [.. places.Where(p => p.Type == element)],
			2 or 3 => [.. pool.Where(p => !p.Type.IsArray && p.Type != Types.StringType && !RuntimeStructures.IsLibrary(p.Type)).SelectMany(p => GetFields(p.Type).Where(f => f.Type == element).Select(f => (p.Address + (uint)f.Offset, f.Type)))],
			4 => [.. pool.Where(p => p.Type.IsArray && p.Type.Element == element && RuntimeStructures.ReadLength(memory, p.Address) > 0).Select(p => (p.Address + (uint)(RuntimeStructures.ArrayHeaderSize + random.Next(RuntimeStructures.ReadLength(memory, p.Address)) * element.Size), element))],
			_ => [],
		};
		(ulong Address, WitnessType Type) place;
		if (known.Length > 0)
		{
			place = known[random.Next(known.Length)];
		}
		else
		{
			byte[] bytes = CreateBytes(element, 1);
			place = (structures.Allocate(Math.Max(bytes.Length, 1)), element);
			memory.Write(place.Address, bytes);
		}
		places.Add(place);
		return NativeValue.OfAddress(place.Address);
	}

	/// <summary>
	/// Makes the bytes of a variable.
	/// </summary>
	public byte[] CreateBytes(WitnessType type, int depth)
	{
		if (type.IsEnum)
		{
			return CreateEnum(type);
		}
		if (type.IsPlace || type.IsPointer || type.IsParameter || type.IsOpen)
		{
			throw new NotPossibleException("a value of a pointer or an open type", type.Name);
		}
		switch (type.Kind)
		{
			case Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN:
				return [(byte)random.Next(2)];
			case Il2CppTypeEnum.IL2CPP_TYPE_CHAR:
				return BitConverter.GetBytes((char)(CreateInteger() & 0x7F));
			case Il2CppTypeEnum.IL2CPP_TYPE_R4:
				return BitConverter.GetBytes(unchecked((float)CreateReal()));
			case Il2CppTypeEnum.IL2CPP_TYPE_R8:
				return BitConverter.GetBytes(CreateReal());
			case Il2CppTypeEnum.IL2CPP_TYPE_I or Il2CppTypeEnum.IL2CPP_TYPE_U:
				// Objects of the engine have such a field, and zero means that the object is destroyed.
				return BitConverter.GetBytes(random.Next(isFull ? 40 : 4) == 0 ? 0 : border.GetEngineObject(random.Next(EngineBorder.EngineObjectCount)));
		}
		if (type.IsPrimitive)
		{
			return BitConverter.GetBytes(CreateInteger())[..type.Size];
		}
		return type.IsValueType ? CreateStructure(type, depth) : BitConverter.GetBytes(CreateReference(type, depth));
	}

	private byte[] CreateEnum(WitnessType type)
	{
		object?[] known = [.. type.Definition!.FieldDefaults is { } defaults ? type.Fields.Select((f, i) => f.IsConstant ? defaults[i] : null).Where(v => v is not null) : []];
		long value = known.Length > 0 && random.Next(5) > 0 ? ToInt64(known[random.Next(known.Length)]!) : random.Next(12);
		return BitConverter.GetBytes(value)[..type.Size];
	}

	private static long ToInt64(object value)
	{
		return value is ulong large ? unchecked((long)large) : Convert.ToInt64(value, null);
	}

	/// <summary>
	/// Makes a structure, which is a copy of another one now and then. Otherwise two of them would never be equal.
	/// </summary>
	private byte[] CreateStructure(WitnessType type, int depth)
	{
		if (!values.TryGetValue(type, out List<byte[]>? known))
		{
			values.Add(type, known = []);
		}
		if (known.Count > 0 && random.Next(4) == 0)
		{
			return known[random.Next(known.Count)];
		}
		byte[] result = new byte[type.Size];
		bool isEmpty = type.IsNullable && random.Next(3) == 0;
		if (!isEmpty && type.Fields.Any(f => !f.IsStatic && f.Type.IsPointer))
		{
			// The length of memory that is not there would lead to other memory.
			isEmpty = true;
		}
		foreach (WitnessField field in type.Fields.Where(f => !f.IsStatic && !isEmpty))
		{
			CreateBytes(field.Type, depth + 1).CopyTo(result, field.Offset);
		}
		if (type.IsNullable && !isEmpty)
		{
			result[type.Fields.First(f => !f.IsStatic && f.Type.Kind is Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN).Offset] = 1;
		}
		known.Add(result);
		return result;
	}

	private ulong CreateReference(WitnessType type, int depth)
	{
		if (type == Types.StringType)
		{
			return CreateText();
		}
		int choice = random.Next(10);
		if (choice == 0 && depth > 0 && (!isFull || random.Next(6) == 0))
		{
			return 0;
		}
		if (choice > 6 && depth <= MaximumDepth && hints.Casts.Where(t => t != type && !t.IsOpen && !t.IsArray && t.Definition is { IsAbstract: false, IsInterface: false } && structures.IsAssignable(t, type)).OrderBy(t => t.Name, StringComparer.Ordinal).ToArray() is { Length: > 0 } wanted)
		{
			return CreateObjectOrBox(wanted[random.Next(wanted.Length)], depth);
		}
		if (choice < 4 && type != Types.ObjectType && pool.Where(p => structures.IsAssignable(p.Type, type)).ToArray() is { Length: > 0 } known)
		{
			return known[random.Next(known.Length)].Address;
		}
		if (depth > MaximumDepth || pool.Count > MaximumObjects)
		{
			return 0;
		}
		if (type == Types.ObjectType)
		{
			string[] simple = ["System.Int32", "System.Single", "System.String", "System.Boolean", "System.Int64", "System.Object"];
			return CreateObjectOrBox(Types.FindLibraryType(simple[random.Next(simple.Length)]), depth);
		}
		if (type.IsArray)
		{
			return CreateArray(type, depth);
		}
		if (type.Definition is null)
		{
			return 0;
		}
		if (IsDelegate(type))
		{
			return type.Definition.IsAbstract ? 0 : border.CreateDelegate(type);
		}
		if (type.Definition.Namespace?.StartsWith("System", StringComparison.Ordinal) is true && RuntimeStructures.IsLibrary(type))
		{
			return CreateLibraryObject(type, depth);
		}
		WitnessType? candidate = type.Definition.IsAbstract || type.IsInterface || random.Next(3) == 0 ? FindCandidate(type) : type;
		return candidate is null ? 0 : CreateObject(candidate, depth, true);
	}

	private ulong CreateObjectOrBox(WitnessType type, int depth)
	{
		if (type == Types.StringType)
		{
			return CreateText();
		}
		if (!type.IsValueType)
		{
			return IsDelegate(type) ? border.CreateDelegate(type) : CreateObject(type, depth, type != Types.ObjectType);
		}
		byte[] bytes = CreateBytes(type, depth);
		ulong address = structures.NewObject(type);
		memory.Write(address + WitnessType.HeaderSize, bytes);
		pool.Add((address, type));
		return address;
	}

	private ulong CreateObject(WitnessType type, int depth, bool fill)
	{
		ulong address = structures.NewObject(type);
		pool.Add((address, type));
		if (fill)
		{
			foreach (WitnessField field in GetFields(type))
			{
				Fill(address + (uint)field.Offset, field, depth + 1);
			}
		}
		return address;
	}

	private void Fill(ulong address, WitnessField field, int depth)
	{
		byte[] bytes;
		try
		{
			bytes = CreateBytes(field.Type, depth);
		}
		catch (NotPossibleException)
		{
			// The field stays empty in both runs.
			memory.Write(address, new byte[field.Type.Size]);
			return;
		}
		// The compiler knows that these are never null, and uses them without a check.
		if (field.Name is "<>4__this" or "<>9" && BitConverter.ToUInt64(bytes.Length >= 8 ? bytes : new byte[8]) == 0 && field.Type.IsReference && field.Type.Definition is { IsAbstract: false })
		{
			bytes = BitConverter.GetBytes(CreateObject(field.Type, depth, true));
		}
		memory.Write(address, bytes);
	}

	private ulong CreateArray(WitnessType type, int depth)
	{
		long[] lengths = [.. Enumerable.Range(0, type.Number).Select(_ => (long)(isFull ? 1 : 0) + random.Next(type.Number == 1 ? 7 : 4))];
		int length = (int)lengths.Aggregate(1L, (a, b) => a * b);
		ulong address = structures.NewArray(type, lengths);
		pool.Add((address, type));
		for (int i = 0; i < length; i++)
		{
			memory.Write(address + (uint)(RuntimeStructures.ArrayHeaderSize + i * type.Element!.Size), CreateBytes(type.Element, depth + 1));
		}
		return address;
	}

	/// <summary>
	/// Makes the objects of the class library whose fields can be filled without running its code. Others stay null.
	/// </summary>
	private ulong CreateLibraryObject(WitnessType type, int depth)
	{
		WitnessType? list = type.Definition!.Name switch
		{
			"List`1" => type,
			"IEnumerable`1" or "ICollection`1" or "IList`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1" => Types.Find("mscorlib", "System.Collections.Generic.List`1") is { } definition ? Types.Get(definition, type.Arguments) : null,
			_ => null,
		};
		if (list is not null)
		{
			ulong address = structures.NewObject(list);
			pool.Add((address, list));
			WitnessField items = list.FindField("_items");
			ulong array = CreateArray(items.Type, depth);
			memory.WriteNumber(address + (uint)items.Offset, sizeof(ulong), array);
			memory.WriteNumber(address + (uint)list.FindField("_size").Offset, sizeof(int), (ulong)random.Next(RuntimeStructures.ReadLength(memory, array) + 1));
			return address;
		}
		if (type.Definition.Name == "Exception" && type.Definition.Namespace == "System")
		{
			return CreateObject(type, MaximumDepth, false);
		}
		return 0;
	}

	private ulong CreateText()
	{
		int choice = random.Next(8);
		if (choice == 0 && (!isFull || random.Next(6) == 0))
		{
			return 0;
		}
		string text = choice < 4 && hints.Texts.Count > 0 ? hints.Texts.ElementAt(random.Next(hints.Texts.Count)) : Texts[random.Next(Texts.Length)];
		ulong address = structures.NewText(text);
		pool.Add((address, Types.StringType));
		return address;
	}

	private WitnessType? FindCandidate(WitnessType type)
	{
		if (type.Definition is null)
		{
			return null;
		}
		List<Il2CppTypeDefinition> found = [];
		HashSet<Il2CppTypeDefinition> known = new(ReferenceEqualityComparer.Instance);
		Queue<Il2CppTypeDefinition> queue = new([type.Definition]);
		while (queue.TryDequeue(out Il2CppTypeDefinition? current) && known.Count < MaximumCandidates)
		{
			if (!known.Add(current))
			{
				continue;
			}
			if (!current.IsAbstract && !current.IsInterface && !current.IsValueType && current.GenericContainer is null)
			{
				found.Add(current);
			}
			foreach (Il2CppTypeDefinition next in Types.GetDerived(current))
			{
				queue.Enqueue(next);
			}
		}
		WitnessType[] candidates = [.. found.Select(d => Types.Get(d, [])).Where(t => structures.IsAssignable(t, type))];
		return candidates.Length == 0 ? null : candidates[random.Next(candidates.Length)];
	}

	private bool IsDelegate(WitnessType type)
	{
		return type.Extends(Types.FindLibraryType("System.Delegate"));
	}

	/// <summary>
	/// The fields of an object, those of its base types included.
	/// </summary>
	public static IEnumerable<WitnessField> GetFields(WitnessType type)
	{
		for (WitnessType? current = type; current is not null; current = current.Parent)
		{
			foreach (WitnessField field in current.Fields.Where(f => !f.IsStatic))
			{
				yield return field;
			}
		}
	}

	private long CreateInteger()
	{
		return random.Next(7) switch
		{
			0 => random.NextInt64(long.MinValue, long.MaxValue),
			1 or 2 => random.Next(-4, 14),
			3 or 4 when hints.Integers.Count > 0 => unchecked(hints.Integers.ElementAt(random.Next(hints.Integers.Count)) + random.Next(-1, 2)),
			5 when hints.Integers.Count > 0 => unchecked(hints.Integers.ElementAt(random.Next(hints.Integers.Count)) * random.Next(-3, 20)),
			_ => Numbers[random.Next(Numbers.Length)],
		};
	}

	private double CreateReal()
	{
		if (hasMissingNumbers && random.Next(3) == 0)
		{
			return double.NaN;
		}
		return random.Next(4) switch
		{
			0 => RealNumbers[random.Next(RealNumbers.Length)],
			1 when hints.Reals.Count > 0 => hints.Reals.ElementAt(random.Next(hints.Reals.Count)) + (random.Next(3) - 1) * 0.5 * random.Next(2),
			2 => random.Next(-4, 14),
			_ => random.Next(-4000, 4000) / 16.0,
		};
	}
}
