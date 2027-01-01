using System.Runtime.Intrinsics;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// How the methods of IL2CPP get their arguments and give their results on Windows with x86-64.
/// </summary>
/// <remarks>
/// Every argument has a place of 8 bytes. A structure with 1, 2, 4 or 8 bytes is passed like a number, and of any other one only the address
/// is. A result that does not fit into a register goes to an address that is the first argument. The last argument describes the method.
/// </remarks>
internal static class CallingConvention
{
	/// <summary>
	/// Whether values of a type are passed directly.
	/// </summary>
	public static bool FitsRegister(WitnessType type)
	{
		return !type.IsValueType || type.Size is 1 or 2 or 4 or 8;
	}

	/// <summary>
	/// Whether the caller gives a place for the result.
	/// </summary>
	public static bool HasResultPlace(WitnessMethod method)
	{
		return !method.Result.IsVoid && !FitsRegister(method.Result);
	}

	/// <summary>
	/// Goes from the object in the arguments to the value in it, like the code that a table of virtual methods has for a structure.
	/// </summary>
	/// <param name="processor">The processor at the start of the call.</param>
	/// <param name="hasResultPlace">Whether the first argument is the place for the result, so that the object is the second one.</param>
	public static void Unbox(EmulatedProcessor processor, bool hasResultPlace)
	{
		processor.Registers[hasResultPlace ? EmulatedProcessor.Rdx : EmulatedProcessor.Rcx] += WitnessType.HeaderSize;
	}

	/// <summary>
	/// The types of all arguments: the object, then the parameters.
	/// </summary>
	public static WitnessType[] GetArgumentTypes(WitnessMethod method, WitnessTypes types)
	{
		return method.IsStatic ? method.Parameters : [method.Owner.IsValueType ? types.GetPlace(method.Owner) : method.Owner, .. method.Parameters];
	}

	/// <summary>
	/// Reads the arguments of a method whose code is about to run.
	/// </summary>
	public static byte[][] ReadArguments(EmulatedMachine machine, WitnessMethod method, WitnessType[] types)
	{
		int first = HasResultPlace(method) ? 1 : 0;
		byte[][] result = new byte[types.Length][];
		for (int i = 0; i < types.Length; i++)
		{
			ulong bits = types[i].IsReal ? machine.GetRealArgument(first + i) : machine.GetArgument(first + i);
			result[i] = FitsRegister(types[i]) ? BitConverter.GetBytes(bits)[..types[i].Size] : machine.Memory.ReadBytes(bits, types[i].Size);
		}
		return result;
	}

	/// <summary>
	/// Gives the result of a method in place of its code.
	/// </summary>
	public static void WriteResult(EmulatedMachine machine, WitnessMethod method, byte[] value)
	{
		if (method.Result.IsVoid)
		{
			return;
		}
		if (HasResultPlace(method))
		{
			ulong place = machine.GetArgument(0);
			machine.Memory.Write(place, value);
			machine.Processor.Result = place;
			return;
		}
		Span<byte> bits = stackalloc byte[sizeof(ulong)];
		bits.Clear();
		value.CopyTo(bits);
		if (method.Result.IsReal)
		{
			machine.Processor.Vectors[0] = Vector128.CreateScalar(BitConverter.ToUInt64(bits)).AsByte();
		}
		else
		{
			machine.Processor.Result = BitConverter.ToUInt64(bits);
		}
	}

	/// <summary>
	/// Calls the machine code of a method.
	/// </summary>
	/// <param name="machine">The machine.</param>
	/// <param name="method">The method, which says how the arguments are passed.</param>
	/// <param name="address">The code.</param>
	/// <param name="info">The description of the method.</param>
	/// <param name="types">The types of the arguments.</param>
	/// <param name="arguments">The arguments.</param>
	/// <param name="frame">Gives memory for structures until the call is over.</param>
	public static NativeValue Call(EmulatedMachine machine, WitnessMethod method, ulong address, ulong info, WitnessType[] types, ReadOnlySpan<NativeValue> arguments, Func<int, ulong> frame)
	{
		List<(ulong, bool)> values = [];
		ulong place = 0;
		if (HasResultPlace(method))
		{
			place = frame.Invoke(method.Result.Size);
			machine.Memory.Write(place, new byte[method.Result.Size]);
			values.Add((place, false));
		}
		Span<byte> bits = stackalloc byte[sizeof(ulong)];
		for (int i = 0; i < types.Length; i++)
		{
			byte[] bytes = arguments[i].ToBytes(types[i]);
			if (FitsRegister(types[i]))
			{
				bits.Clear();
				bytes.CopyTo(bits);
				values.Add((BitConverter.ToUInt64(bits), types[i].IsReal));
			}
			else
			{
				ulong copy = frame.Invoke(bytes.Length);
				machine.Memory.Write(copy, bytes);
				values.Add((copy, false));
			}
		}
		values.Add((info, false));
		ulong result = machine.Call(address, [.. values]);
		if (method.Result.IsVoid)
		{
			return default;
		}
		if (place != 0)
		{
			return NativeValue.Read(method.Result, machine.Memory.GetBytes(place, method.Result.Size));
		}
		ulong value = method.Result.IsReal ? Vector128.AsUInt64(machine.Processor.Vectors[0])[0] : result;
		return NativeValue.Read(method.Result, BitConverter.GetBytes(value));
	}
}
