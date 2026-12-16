using System.Globalization;

namespace AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;

internal sealed partial class SgExpressionFactory
{
	/// <summary>
	/// An integer constant with the bits <paramref name="bits"/>.
	/// </summary>
	/// <remarks>
	/// Unlike <see cref="Constant"/>, which treats -0 and 0 as the same float, every bit pattern is its own constant.
	/// </remarks>
	public SgExpression IntegerConstant(uint bits)
	{
		string key = $"ic|{bits.ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => new SgExpression(nextId++, SgOp.IntegerConstant, [], new SgExpressionData(Bits: bits)));
	}

	/// <summary>
	/// An integer operation or conversion of <see cref="SgIntegerOps"/>, folded when its operands are constant.
	/// </summary>
	/// <param name="op">The operation; see <see cref="SgIntegerOps.IsBitOperation"/>.</param>
	/// <param name="operands">The operands, as many as <see cref="SgIntegerOps.GetOperandCount"/> says.</param>
	/// <exception cref="ArgumentException"><paramref name="op"/> is not an integer operation or has another number of operands.</exception>
	public SgExpression Integer(SgOp op, params SgExpression[] operands)
	{
		if (!SgIntegerOps.IsBitOperation(op) || op == SgOp.IntegerConstant || operands.Length != SgIntegerOps.GetOperandCount(op))
		{
			throw new ArgumentException($"{op} with {operands.Length.ToString(CultureInfo.InvariantCulture)} operands is not an integer operation.", nameof(op));
		}
		if (SgIntegerOps.TryFold(op, operands, out uint bits))
		{
			return op is SgOp.IntToFloat or SgOp.UIntToFloat ? FloatBits(bits) : IntegerConstant(bits);
		}
		SgExpression[] children = new SgExpression[operands.Length];
		for (int i = 0; i < operands.Length; i++)
		{
			// A float constant read as an integer is its bits; the integer form keeps them apart from -0 and 0.
			children[i] = !SgIntegerOps.ReadsFloats(op) && operands[i].Op == SgOp.Constant
				? IntegerConstant(BitConverter.SingleToUInt32Bits(operands[i].Value))
				: operands[i];
		}
		if (SgIntegerOps.IsCommutative(op))
		{
			children = Sort([.. children]);
		}
		return Node(op, children);
	}

	/// <summary>
	/// A comparison of integer patterns, signed or unsigned.
	/// </summary>
	/// <remarks>
	/// Equality does not depend on the sign, so equal and not equal comparisons are always created as signed ones.
	/// </remarks>
	public SgExpression IntegerCompare(SgCompare relation, SgExpression left, SgExpression right, bool unsigned)
	{
		if (relation is SgCompare.Equal or SgCompare.NotEqual || !unsigned)
		{
			return Compare(relation, left, right, true);
		}
		string key = $"cmp|{relation}|True|unsigned|{left.Id.ToString(CultureInfo.InvariantCulture)}|{right.Id.ToString(CultureInfo.InvariantCulture)}";
		return Intern(key, () => Finish(new SgExpression(nextId++, SgOp.Compare, [left, right], new SgExpressionData(Relation: relation, IsIntegerComparison: true, IsUnsignedComparison: true))));
	}

	/// <summary>
	/// A float constant from its bits: the value when it is finite and not -0, otherwise the bits as an integer constant, which
	/// keeps them exactly.
	/// </summary>
	private SgExpression FloatBits(uint bits)
	{
		float value = BitConverter.UInt32BitsToSingle(bits);
		return float.IsFinite(value) && bits != 0x80000000u ? Constant(value) : IntegerConstant(bits);
	}
}
