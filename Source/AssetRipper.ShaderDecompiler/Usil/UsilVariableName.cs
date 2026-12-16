namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The variable a register operand is written as when the HLSL writer gives registers readable names.
/// </summary>
/// <remarks>
/// The operand keeps its register, mask and storage, which every writer decision is based on; only the text changes. A
/// variable holds some of the register's components, packed in order: <see cref="ComponentMap"/> gives, for each register
/// component, its component in the variable, or -1 when the variable does not hold it. A selection of every component of
/// the variable in order is written without a swizzle.
/// </remarks>
/// <param name="FloatName">The name of the variable that holds the float values.</param>
/// <param name="IntegerName">The name of the variable that holds the integer values (see <see cref="UsilOperand.IntegerStorage"/>).</param>
/// <param name="ComponentMap">For each of the four register components, its component in the variable, or -1.</param>
/// <param name="Width">The number of components of the variable.</param>
internal sealed record class UsilVariableName(string FloatName, string IntegerName, int[] ComponentMap, int Width)
{
	/// <summary>
	/// Creates a name for a variable that holds the register components in <paramref name="lanes"/>, a bit mask with bit
	/// <c>c</c> set for component <c>c</c>.
	/// </summary>
	public static UsilVariableName ForLanes(string floatName, string integerName, int lanes)
	{
		int[] map = [-1, -1, -1, -1];
		int width = 0;
		for (int component = 0; component < 4; component++)
		{
			if ((lanes & (1 << component)) != 0)
			{
				map[component] = width;
				width++;
			}
		}
		return new UsilVariableName(floatName, integerName, map, width);
	}

	/// <summary>
	/// Creates a name for a variable or member that holds <paramref name="width"/> components, which start at register
	/// component <paramref name="firstComponent"/>.
	/// </summary>
	public static UsilVariableName ForRange(string name, int firstComponent, int width)
	{
		int[] map = [-1, -1, -1, -1];
		for (int k = 0; k < width && firstComponent + k < 4; k++)
		{
			map[firstComponent + k] = k;
		}
		return new UsilVariableName(name, name, map, width);
	}

	/// <summary>
	/// Writes the selection of register components <paramref name="mask"/> from this variable, such as <c>.xy</c>, or an
	/// empty string for every component of the variable in order.
	/// </summary>
	/// <exception cref="InvalidOperationException">A component is not held by the variable.</exception>
	public string GetSwizzle(int[] mask)
	{
		bool identity = mask.Length == Width;
		Span<char> chars = stackalloc char[mask.Length + 1];
		chars[0] = '.';
		for (int i = 0; i < mask.Length; i++)
		{
			int component = mask[i];
			int mapped = component is >= 0 and <= 3 ? ComponentMap[component] : -1;
			if (mapped < 0)
			{
				throw new InvalidOperationException($"Component {component} is not part of the variable {FloatName}.");
			}
			identity &= mapped == i;
			chars[i + 1] = UsilConstants.MaskChars[mapped];
		}
		return identity ? string.Empty : new string(chars);
	}
}
