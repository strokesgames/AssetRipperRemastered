using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// What each ARM64 instruction does to registers, flags and memory.
/// </summary>
/// <remarks>
/// <para>
/// The meaning is exact. An instruction or a form of one that is not implemented is refused.
/// </para>
/// <para>
/// Jumps, calls, returns, barriers, divisions and atomic operations are not here: they need to know more than the state.
/// </para>
/// </remarks>
internal static class Arm64Semantics
{
	/// <summary>
	/// Executes an instruction.
	/// </summary>
	/// <exception cref="StubException">The instruction is not implemented, or one of its addresses is not understood.</exception>
	public static void Execute(Arm64Machine machine, in Arm64Code code)
	{
		if (!Arm64IntegerSemantics.TryExecute(machine, code) && !Arm64MemorySemantics.TryExecute(machine, code)
			&& !Arm64FloatSemantics.TryExecute(machine, code) && !Arm64VectorSemantics.TryExecute(machine, code))
		{
			throw Refuse(code);
		}
	}

	/// <summary>
	/// The condition under which a conditional jump is taken, or null if the instruction is none.
	/// </summary>
	public static Term? GetCondition(Arm64Machine machine, in Arm64Code code)
	{
		TermFactory terms = machine.Terms;
		switch (code.Operation)
		{
			case Arm64Operation.JumpIf:
				return Arm64Conditions.Get(terms, machine.Flags, code.Condition);
			case Arm64Operation.JumpIfZero:
				Term isZero = terms.IsZero(machine.ReadGeneral(code.Rd, code.Width));
				return code.Has(24) ? terms.Not(isZero) : isZero;
			case Arm64Operation.JumpIfBit:
				Term bit = terms.Extract(machine.ReadGeneral(code.Rd, 64), (code.Has(31) ? 32 : 0) + code.Get(19, 5), 1);
				return code.Has(24) ? bit : terms.Not(bit);
			default:
				return null;
		}
	}

	/// <summary>
	/// The exception for an instruction that is not implemented.
	/// </summary>
	public static StubException Refuse(in Arm64Code code)
	{
		return new StubException(StubReason.UnsupportedInstruction, code.Name);
	}
}
