using LibCpp2IL.BinaryStructures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A value while it is not in the memory: an argument, a result or what an instruction works with.
/// </summary>
/// <param name="Kind">What the value is.</param>
/// <param name="Bits">The bits of a number or an address. A number with 4 bytes is filled up with zeros.</param>
/// <param name="Bytes">The bytes of a structure, or null.</param>
internal readonly record struct NativeValue(NativeKind Kind, ulong Bits, byte[]? Bytes)
{
	/// <summary>
	/// Zero, or no object.
	/// </summary>
	public static NativeValue Null => new(NativeKind.Address, 0, null);

	/// <summary>
	/// The number with 4 bytes.
	/// </summary>
	public int Int32 => unchecked((int)Bits);

	/// <summary>
	/// The number with 8 bytes.
	/// </summary>
	public long Int64 => unchecked((long)Bits);

	/// <summary>
	/// The number as one with 8 bytes, whatever it is now.
	/// </summary>
	public long Wide => Kind is NativeKind.Int32 ? Int32 : Int64;

	/// <summary>
	/// The number with a fraction, whatever its size is.
	/// </summary>
	public double Real => Kind is NativeKind.Single ? BitConverter.UInt32BitsToSingle(unchecked((uint)Bits)) : BitConverter.UInt64BitsToDouble(Bits);

	/// <summary>
	/// The number with a fraction and 4 bytes.
	/// </summary>
	public float Single => BitConverter.UInt32BitsToSingle(unchecked((uint)Bits));

	/// <summary>
	/// Whether it is a number with a fraction.
	/// </summary>
	public bool IsReal => Kind is NativeKind.Single or NativeKind.Double;

	/// <summary>
	/// A number with 4 bytes.
	/// </summary>
	public static NativeValue Of(int value)
	{
		return new NativeValue(NativeKind.Int32, unchecked((uint)value), null);
	}

	/// <summary>
	/// A number with 8 bytes.
	/// </summary>
	public static NativeValue Of(long value)
	{
		return new NativeValue(NativeKind.Int64, unchecked((ulong)value), null);
	}

	/// <summary>
	/// A number with a fraction and 4 bytes.
	/// </summary>
	public static NativeValue Of(float value)
	{
		return new NativeValue(NativeKind.Single, BitConverter.SingleToUInt32Bits(value), null);
	}

	/// <summary>
	/// A number with a fraction and 8 bytes.
	/// </summary>
	public static NativeValue Of(double value)
	{
		return new NativeValue(NativeKind.Double, BitConverter.DoubleToUInt64Bits(value), null);
	}

	/// <summary>
	/// An address or the number with the size of one.
	/// </summary>
	public static NativeValue OfAddress(ulong value)
	{
		return new NativeValue(NativeKind.Address, value, null);
	}

	/// <summary>
	/// Makes a value of the bytes of a variable. Small numbers are filled up to 4 bytes.
	/// </summary>
	public static NativeValue Read(WitnessType type, ReadOnlySpan<byte> bytes)
	{
		WitnessType plain = type.IsValueType ? type.Underlying : type;
		return plain.Kind switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN or Il2CppTypeEnum.IL2CPP_TYPE_U1 => Of((int)bytes[0]),
			Il2CppTypeEnum.IL2CPP_TYPE_I1 => Of((int)unchecked((sbyte)bytes[0])),
			Il2CppTypeEnum.IL2CPP_TYPE_CHAR or Il2CppTypeEnum.IL2CPP_TYPE_U2 => Of((int)BitConverter.ToUInt16(bytes)),
			Il2CppTypeEnum.IL2CPP_TYPE_I2 => Of((int)BitConverter.ToInt16(bytes)),
			Il2CppTypeEnum.IL2CPP_TYPE_I4 or Il2CppTypeEnum.IL2CPP_TYPE_U4 => Of(BitConverter.ToInt32(bytes)),
			Il2CppTypeEnum.IL2CPP_TYPE_I8 or Il2CppTypeEnum.IL2CPP_TYPE_U8 => Of(BitConverter.ToInt64(bytes)),
			Il2CppTypeEnum.IL2CPP_TYPE_R4 => Of(BitConverter.ToSingle(bytes)),
			Il2CppTypeEnum.IL2CPP_TYPE_R8 => Of(BitConverter.ToDouble(bytes)),
			_ when plain.IsStructure => new NativeValue(NativeKind.Structure, 0, bytes[..plain.Size].ToArray()),
			_ => OfAddress(BitConverter.ToUInt64(bytes)),
		};
	}

	/// <summary>
	/// The bytes of a variable that gets this value.
	/// </summary>
	public byte[] ToBytes(WitnessType type)
	{
		WitnessType plain = type.IsValueType ? type.Underlying : type;
		if (Bytes is not null)
		{
			return Bytes.Length == plain.Size ? Bytes : throw new NotPossibleException("a structure of another size", type.Name);
		}
		if (plain.IsStructure)
		{
			throw new NotPossibleException("a number in the place of a structure", type.Name);
		}
		NativeValue value = plain.Kind switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_R4 when Kind is NativeKind.Double => Of(unchecked((float)Real)),
			Il2CppTypeEnum.IL2CPP_TYPE_R8 when Kind is NativeKind.Single => Of(Real),
			_ when plain.Size == sizeof(long) && Kind is NativeKind.Int32 => Of(Wide),
			_ => this,
		};
		return BitConverter.GetBytes(value.Bits)[..plain.Size];
	}
}

/// <summary>
/// What a <see cref="NativeValue"/> is.
/// </summary>
internal enum NativeKind
{
	/// <summary>
	/// Nothing.
	/// </summary>
	None,

	/// <summary>
	/// A number with 4 bytes, or a smaller one that was filled up.
	/// </summary>
	Int32,

	/// <summary>
	/// A number with 8 bytes.
	/// </summary>
	Int64,

	/// <summary>
	/// An object, a place, a pointer or a number with the size of one.
	/// </summary>
	Address,

	/// <summary>
	/// A number with a fraction and 4 bytes.
	/// </summary>
	Single,

	/// <summary>
	/// A number with a fraction and 8 bytes.
	/// </summary>
	Double,

	/// <summary>
	/// A structure.
	/// </summary>
	Structure,
}
