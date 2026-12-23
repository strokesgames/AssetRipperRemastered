using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the functions that Clang calls to change a number in memory at once on ARM64.
/// </summary>
/// <remarks>
/// Newer processors have an instruction for it and older ones need a loop, so the compiler's library has a function with both. It looks which
/// one it can use, combines <c>x0</c> with the number at the address in <c>x1</c>, and returns the old number. All of the operations here
/// leave the number as it is if <c>x0</c> is zero, which is a way to read it.
/// </remarks>
internal static class Arm64AtomicFunctions
{
	private const int StatusRegister = 15;
	private const int AddendRegister = 16;
	private const int SumRegister = 17;

	/// <summary>
	/// The number of bytes that a function changes by an addition or by setting, clearing or inverting bits, or null if it does something
	/// else.
	/// </summary>
	public static int? FindSize(CodeRunReader code, ulong address)
	{
		CodeRun start = code.Read(address);
		if (start.End is not CodeRunEnd.ConditionalJump || start.Instructions.OfType<Arm64Instruction>().Select(i => i.Value).SkipWhile(c => c.Operation is Arm64Operation.Hint).ToArray() is not
			[
				{ Operation: Arm64Operation.PageAddress, Rd: AddendRegister },
				{ Operation: Arm64Operation.Load, Rd: AddendRegister, Rn: AddendRegister, AccessSize: 1, IsVectorAccess: false },
				{ Operation: Arm64Operation.JumpIfZero, Rd: AddendRegister } decision,
			]
			|| decision.Has(24))
		{
			return null;
		}
		if (Read(code, start.Next) is not [{ Operation: Arm64Operation.Atomic, Rd: 0, Rn: 1, Rm: 0 } change, { Operation: Arm64Operation.Return }]
			|| change.Get(24, 6) != 0b111000 || change.Get(10, 2) != 0 || change.Get(12, 4) > 3)
		{
			return null;
		}
		Arm64Code[] loop = Read(code, decision.Target);
		bool isLoop = loop is
			[
				{ Operation: Arm64Operation.Or, Rd: AddendRegister, Rn: Arm64Code.StackPointerOrZero, Rm: 0 } copy,
				{ Operation: Arm64Operation.LoadExclusive, Rd: 0, Rn: 1 } load,
				{ Rd: SumRegister, Rn: 0, Rm: AddendRegister } sum,
				{ Operation: Arm64Operation.StoreExclusive, Rd: SumRegister, Rn: 1, Rm: StatusRegister } store,
				{ Operation: Arm64Operation.JumpIfZero, Rd: StatusRegister } repetition,
			]
			&& copy.Get(21, 1) == 0 && copy.Get(10, 6) == 0 && IsSameOperation(sum, change.Get(12, 4)) && sum.Get(10, 6) == 0
			&& load.AccessSize == change.AccessSize && store.AccessSize == change.AccessSize
			&& repetition.Has(24) && repetition.Target == load.Address;
		return isLoop && Read(code, loop[^1].Address + Arm64Code.Size) is [{ Operation: Arm64Operation.Return }] or [{ Operation: Arm64Operation.Barrier }, { Operation: Arm64Operation.Return }]
			? change.AccessSize
			: null;
	}

	/// <summary>
	/// Whether an instruction of the loop does the same as the single instruction with a number.
	/// </summary>
	private static bool IsSameOperation(in Arm64Code code, int kind)
	{
		return kind switch
		{
			0 => code.Operation is Arm64Operation.AddShifted && code.Get(29, 2) == 0,
			1 => code.Operation is Arm64Operation.And && !code.Has(29) && code.Has(21),
			2 => code.Operation is Arm64Operation.Xor && !code.Has(21),
			_ => code.Operation is Arm64Operation.Or && !code.Has(21),
		};
	}

	private static Arm64Code[] Read(CodeRunReader code, ulong address)
	{
		return [.. code.Read(address).Instructions.OfType<Arm64Instruction>().Select(i => i.Value)];
	}
}
