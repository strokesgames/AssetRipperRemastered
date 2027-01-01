using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using System.Globalization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// The numbers in a body, as a C# compiler writes them down.
/// </summary>
/// <remarks>
/// The native compiler can leave <c>0.5f * 2f</c> as it is. The decompiler shows it like that, and then the C# compiler only writes the result.
/// </remarks>
internal static class FoldedNumbers
{
	/// <summary>
	/// The largest whole number that does not count. Smaller ones can come from a condition that is written in another way. Of the others, that
	/// is only so for 0 and 1.
	/// </summary>
	private const int LargestSmallNumber = 64;

	/// <summary>
	/// The numbers of a body as text, and whether each one is a whole number. A number can be there more than once.
	/// </summary>
	public static IEnumerable<(string Text, bool IsWhole)> Read(CilMethodBody body)
	{
		List<Number> stack = [];
		foreach (CilInstruction instruction in body.Instructions)
		{
			if (ReadConstant(instruction) is { } constant)
			{
				stack.Add(constant);
				continue;
			}
			if (stack is [.., { } last] && Convert(instruction.OpCode.Code, last) is { } converted)
			{
				stack[^1] = converted;
				continue;
			}
			if (stack is [.., { } a, { } b] && Compute(instruction.OpCode.Code, a, b) is { } result)
			{
				stack.RemoveAt(stack.Count - 1);
				stack[^1] = result;
				continue;
			}
			foreach ((string, bool) number in Describe(stack))
			{
				yield return number;
			}
			stack.Clear();
		}
		foreach ((string, bool) number in Describe(stack))
		{
			yield return number;
		}
	}

	/// <summary>
	/// Whether a whole number does not count.
	/// </summary>
	public static bool IsSmall(Int128 number)
	{
		return number >= -LargestSmallNumber && number <= LargestSmallNumber;
	}

	private static Number? ReadConstant(CilInstruction instruction)
	{
		return instruction.IsLdcI4() ? new Number(instruction.GetLdcI4Constant(), 0, NumberKind.Integer) : instruction.Operand switch
		{
			long number => new Number(number, 0, NumberKind.Integer),
			float number => new Number(0, number, NumberKind.Single),
			double number => new Number(0, number, NumberKind.Double),
			_ => null,
		};
	}

	private static Number? Convert(CilCode code, Number number)
	{
		double value = number.Kind is NumberKind.Integer ? number.Integer : number.Value;
		return code switch
		{
			CilCode.Conv_R4 => new Number(0, (float)value, NumberKind.Single),
			CilCode.Conv_R8 => new Number(0, value, NumberKind.Double),
			_ => null,
		};
	}

	private static Number? Compute(CilCode code, Number a, Number b)
	{
		if (a.Kind is NumberKind.Integer || b.Kind is NumberKind.Integer)
		{
			return null;
		}
		double? result = code switch
		{
			CilCode.Add => a.Value + b.Value,
			CilCode.Sub => a.Value - b.Value,
			CilCode.Mul => a.Value * b.Value,
			CilCode.Div => a.Value / b.Value,
			_ => null,
		};
		return result is not { } value ? null
			: a.Kind is NumberKind.Single && b.Kind is NumberKind.Single ? new Number(0, (float)value, NumberKind.Single)
			: new Number(0, value, NumberKind.Double);
	}

	private static IEnumerable<(string Text, bool IsWhole)> Describe(IEnumerable<Number> numbers)
	{
		return numbers.Where(n => n.Kind is NumberKind.Integer ? !IsSmall(n.Integer) : n.Value is not (0 or 1))
			.Select(n => n.Kind is NumberKind.Integer ? (n.Integer.ToString(CultureInfo.InvariantCulture), true) : (n.Value.ToString("R", CultureInfo.InvariantCulture), false));
	}

	private enum NumberKind
	{
		Integer,
		Single,
		Double,
	}

	private readonly record struct Number(long Integer, double Value, NumberKind Kind);
}
