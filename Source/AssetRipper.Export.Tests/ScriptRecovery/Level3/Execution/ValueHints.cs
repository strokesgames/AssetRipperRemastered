using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The constants of a method. Values near them make its conditions true more often than random ones.
/// </summary>
/// <param name="Integers">The whole numbers.</param>
/// <param name="Reals">The numbers with a fraction.</param>
/// <param name="Texts">The strings.</param>
/// <param name="Types">The full names of the types that objects are cast to.</param>
internal sealed record ValueHints(IReadOnlyList<long> Integers, IReadOnlyList<double> Reals, IReadOnlyList<string> Texts, IReadOnlyList<string> Types)
{
	/// <summary>
	/// Reads the constants of a method.
	/// </summary>
	public static ValueHints Read(CilMethodBody body)
	{
		SortedSet<long> integers = [];
		SortedSet<double> reals = [];
		SortedSet<string> texts = new(StringComparer.Ordinal);
		SortedSet<string> types = new(StringComparer.Ordinal);
		foreach (CilInstruction instruction in body.Instructions)
		{
			if (instruction.IsLdcI4())
			{
				integers.Add(instruction.GetLdcI4Constant());
			}
			else if (instruction.Operand is long number)
			{
				integers.Add(number);
			}
			else if (instruction.Operand is float single)
			{
				reals.Add(single);
			}
			else if (instruction.Operand is double real)
			{
				reals.Add(real);
			}
			else if (instruction.Operand is string text)
			{
				texts.Add(text);
			}
			else if (instruction.OpCode.Code is CilCode.Isinst or CilCode.Castclass or CilCode.Unbox or CilCode.Unbox_Any && instruction.Operand is ITypeDefOrRef type)
			{
				types.Add(type.FullName);
			}
			else if (instruction.OpCode.Code is CilCode.Switch && instruction.Operand is IList<ICilLabel> labels)
			{
				integers.Add(labels.Count - 1);
			}
		}
		return new ValueHints([.. integers], [.. reals], [.. texts], [.. types]);
	}

	/// <summary>
	/// The constants of two methods.
	/// </summary>
	public ValueHints With(ValueHints other)
	{
		return new ValueHints([.. Integers.Union(other.Integers)], [.. Reals.Union(other.Reals)], [.. Texts.Union(other.Texts, StringComparer.Ordinal)], [.. Types.Union(other.Types, StringComparer.Ordinal)]);
	}
}
