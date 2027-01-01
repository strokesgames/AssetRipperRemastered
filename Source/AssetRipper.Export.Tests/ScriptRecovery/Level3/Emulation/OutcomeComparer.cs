using LibCpp2IL.BinaryStructures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Compares what two versions of a method have left behind.
/// </summary>
/// <remarks>
/// New objects can have other addresses. Two references are the same if they lead to objects that correspond, so an object that is a copy in
/// one memory and the original in the other one is a difference.
/// </remarks>
/// <param name="structures">The structures of the runtime.</param>
/// <param name="first">The memory after the first version.</param>
/// <param name="second">The memory after the second version.</param>
internal sealed class OutcomeComparer(RuntimeStructures structures, IMemoryReader first, IMemoryReader second)
{
	private readonly Dictionary<ulong, ulong> counterparts = [];
	private readonly Dictionary<ulong, ulong> reverse = [];
	private readonly Queue<(ulong A, ulong B, string Path)> queue = new();

	/// <summary>
	/// Compares two values and everything that they lead to.
	/// </summary>
	/// <returns>The first difference, or null.</returns>
	public string? Compare(WitnessType type, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, string path)
	{
		if (CompareValue(type, a, b, path) is { } difference)
		{
			return difference;
		}
		while (queue.TryDequeue(out (ulong A, ulong B, string Path) pair))
		{
			if (CompareObject(pair.A, pair.B, pair.Path) is { } deeper)
			{
				return deeper;
			}
		}
		return null;
	}

	/// <summary>
	/// Compares a variable that is at the same address in both memories.
	/// </summary>
	public string? Compare(WitnessType type, ulong address, string path)
	{
		return Compare(type, first.ReadBytes(address, type.Size), second.ReadBytes(address, type.Size), path);
	}

	private string? CompareValue(WitnessType type, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, string path)
	{
		if (type.IsStructure)
		{
			foreach (WitnessField field in type.Fields.Where(f => !f.IsStatic))
			{
				int size = field.Type.Size;
				if (CompareValue(field.Type, a.Slice(field.Offset, size), b.Slice(field.Offset, size), $"{path}.{field.Name}") is { } difference)
				{
					return difference;
				}
			}
			return null;
		}
		if (type.IsReference)
		{
			ulong x = BitConverter.ToUInt64(a);
			ulong y = BitConverter.ToUInt64(b);
			if (x == 0 || y == 0)
			{
				return x == y ? null : $"{path}: {Describe(first, x)} instead of {Describe(second, y)}";
			}
			if (counterparts.TryGetValue(x, out ulong known) || reverse.ContainsKey(y))
			{
				return known == y ? null : $"{path}: another object";
			}
			counterparts.Add(x, y);
			reverse.Add(y, x);
			queue.Enqueue((x, y, path));
			return null;
		}
		if (a.SequenceEqual(b))
		{
			return null;
		}
		if (type.IsPointer || type.IsPlace)
		{
			// The variables of the two versions are at different places. What is there belongs to nobody afterwards.
			return IsVariable(BitConverter.ToUInt64(a)) && IsVariable(BitConverter.ToUInt64(b)) ? null : $"{path}: another place";
		}
		return type.Kind switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_R4 when float.IsNaN(BitConverter.ToSingle(a)) && float.IsNaN(BitConverter.ToSingle(b)) => null,
			Il2CppTypeEnum.IL2CPP_TYPE_R8 when double.IsNaN(BitConverter.ToDouble(a)) && double.IsNaN(BitConverter.ToDouble(b)) => null,
			Il2CppTypeEnum.IL2CPP_TYPE_R4 => $"{path}: {BitConverter.ToSingle(a):R} instead of {BitConverter.ToSingle(b):R}",
			Il2CppTypeEnum.IL2CPP_TYPE_R8 => $"{path}: {BitConverter.ToDouble(a):R} instead of {BitConverter.ToDouble(b):R}",
			// Every truth value but zero is true.
			Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN when a[0] != 0 && b[0] != 0 => null,
			_ => $"{path}: {ToNumber(a)} instead of {ToNumber(b)}",
		};
	}

	private static bool IsVariable(ulong address)
	{
		return EmulatedMachine.IsOnStack(address) || IlMachine.IsVariable(address);
	}

	private string? CompareObject(ulong a, ulong b, string path)
	{
		if (a == b && RuntimeStructures.IsInLibrary(a))
		{
			return null;
		}
		WitnessType type = structures.GetObjectType(first, a);
		WitnessType other = structures.GetObjectType(second, b);
		if (type != other)
		{
			return $"{path}: {type} instead of {other}";
		}
		if (type == structures.Types.StringType)
		{
			string x = RuntimeStructures.ReadText(first, a);
			string y = RuntimeStructures.ReadText(second, b);
			return x == y ? null : $"{path}: \"{x}\" instead of \"{y}\"";
		}
		if (type.IsArray)
		{
			int length = RuntimeStructures.ReadLength(first, a);
			if (length != RuntimeStructures.ReadLength(second, b))
			{
				return $"{path}: {length} elements instead of {RuntimeStructures.ReadLength(second, b)}";
			}
			if (type.Number > 1 && !RuntimeStructures.ReadLengths(first, a, type.Number).SequenceEqual(RuntimeStructures.ReadLengths(second, b, type.Number)))
			{
				return $"{path}: other dimensions";
			}
			int size = type.Element!.Size;
			byte[] x = first.ReadBytes(a + RuntimeStructures.ArrayHeaderSize, length * size);
			byte[] y = second.ReadBytes(b + RuntimeStructures.ArrayHeaderSize, length * size);
			for (int i = 0; i < length; i++)
			{
				if (CompareValue(type.Element, x.AsSpan(i * size, size), y.AsSpan(i * size, size), $"{path}[{i}]") is { } difference)
				{
					return difference;
				}
			}
			return null;
		}
		byte[] left = first.ReadBytes(a, type.InstanceSize);
		byte[] right = second.ReadBytes(b, type.InstanceSize);
		foreach (WitnessField field in WitnessWorld.GetFields(type))
		{
			int size = field.Type.Size;
			if (field.Owner.Name == "System.Exception" && IsUnimportant(field, left, right))
			{
				continue;
			}
			// A delegate of nobody has its own address in one of its fields.
			if (field.Name == "method_code" && BitConverter.ToUInt64(left, field.Offset) == a && BitConverter.ToUInt64(right, field.Offset) == b)
			{
				continue;
			}
			if (CompareValue(field.Type, left.AsSpan(field.Offset, size), right.AsSpan(field.Offset, size), $"{path}.{field.Name}") is { } difference)
			{
				return difference;
			}
		}
		return null;
	}

	/// <summary>
	/// The runtime throws exceptions without running their constructor here, and the text in them is not the business of the code. Only a text that both versions
	/// have must be the same.
	/// </summary>
	private static bool IsUnimportant(WitnessField field, byte[] left, byte[] right)
	{
		return field.Name is not ("_message" or "_innerException")
			|| field.Name == "_message" && (BitConverter.ToUInt64(left, field.Offset) == 0 || BitConverter.ToUInt64(right, field.Offset) == 0);
	}

	private string Describe(IMemoryReader reader, ulong address)
	{
		return address == 0 ? "null" : structures.GetObjectType(reader, address) is var type && type == structures.Types.StringType ? $"\"{RuntimeStructures.ReadText(reader, address)}\"" : type.Name;
	}

	private static long ToNumber(ReadOnlySpan<byte> bytes)
	{
		Span<byte> wide = stackalloc byte[sizeof(long)];
		wide.Clear();
		bytes.CopyTo(wide);
		return EmulatedProcessor.Extend(BitConverter.ToUInt64(wide), Math.Max(bytes.Length, 1));
	}
}
