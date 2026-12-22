namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The floating-point constants of IL and what IL2CPP makes of them.
/// </summary>
/// <remarks>
/// IL can load a number with any bits, but if it is not a number, IL2CPP writes <c>std::numeric_limits&lt;float&gt;::quiet_NaN()</c>
/// into the C++ code. So the machine code has the same bits for every such constant, and C# has only one, <see cref="float.NaN"/>.
/// All other bits that are not a number come from code that takes numbers apart, for example a mask with all bits set.
/// </remarks>
internal static class NumberConstants
{
	private const uint SingleNaN = 0x7FC00000;
	private const ulong DoubleNaN = 0x7FF8000000000000;

	/// <summary>
	/// The bits that the machine code has for a constant.
	/// </summary>
	public static uint GetNativeBits(float constant)
	{
		return float.IsNaN(constant) ? SingleNaN : BitConverter.SingleToUInt32Bits(constant);
	}

	/// <inheritdoc cref="GetNativeBits(float)"/>
	public static ulong GetNativeBits(double constant)
	{
		return double.IsNaN(constant) ? DoubleNaN : BitConverter.DoubleToUInt64Bits(constant);
	}

	/// <summary>
	/// The constant for which the machine code has some bits, or null if there is none.
	/// </summary>
	public static float? FindSingle(uint bits)
	{
		float value = BitConverter.UInt32BitsToSingle(bits);
		return float.IsNaN(value) ? bits == SingleNaN ? float.NaN : null : value;
	}

	/// <inheritdoc cref="FindSingle"/>
	public static double? FindDouble(ulong bits)
	{
		double value = BitConverter.UInt64BitsToDouble(bits);
		return double.IsNaN(value) ? bits == DoubleNaN ? double.NaN : null : value;
	}
}
