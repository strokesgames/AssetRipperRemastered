using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instructions <c>div</c> and <c>idiv</c>.
/// </summary>
internal static class X86DivisionSemantics
{
	/// <summary>
	/// Divides the accumulator and stores quotient and remainder.
	/// </summary>
	/// <remarks>
	/// The processor divides a number of twice the width and faults if the quotient does not fit. Compilers only divide numbers of the
	/// width of the divisor, extended to twice that. Then the only faults are the two that <see cref="NativeDivision"/> names, and
	/// any other dividend is refused.
	/// </remarks>
	/// <returns>What the caller needs to decide whether the division can fault.</returns>
	/// <exception cref="StubException">The dividend is not an extended number.</exception>
	public static NativeDivision Execute(InstructionContext context)
	{
		TermFactory terms = context.Terms;
		bool isSigned = context.Instruction.Mnemonic is Mnemonic.Idiv;
		Term divisor = context.Read(0);
		int width = divisor.Width;
		(Register low, Register high) = X86IntegerSemantics.GetAccumulator(width);
		Term dividend = context.State.Read(low);
		Term extension = isSigned ? terms.SignExtend(NativeFlags.GetSign(terms, dividend), width) : terms.Constant(UInt128.Zero, width);
		if (context.State.Read(high) != extension)
		{
			throw new StubException(StubReason.UnsupportedInstruction, $"{context.Instruction.Mnemonic} of a wide number");
		}
		context.State.Write(low, terms.Divide(isSigned, dividend, divisor));
		context.State.Write(high, terms.Remainder(isSigned, dividend, divisor));
		context.State.Flags = NativeFlags.CreateUndefined(terms);
		return new NativeDivision(dividend, divisor, isSigned);
	}
}
