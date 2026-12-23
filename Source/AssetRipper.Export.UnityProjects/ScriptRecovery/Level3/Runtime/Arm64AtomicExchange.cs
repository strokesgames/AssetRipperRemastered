using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes in ARM64 code the function that exchanges a reference if it still is the expected one, see <see cref="AtomicExchange"/>.
/// </summary>
/// <remarks>
/// <para>
/// The exchange itself is a loop of five instructions that goes around until nobody else has written in between. These have to be exactly
/// the ones that every compiler makes.
/// </para>
/// <para>
/// What comes before and behind them is different in every version. So both ways out of the loop are followed to the end: there has to be a
/// barrier, only the garbage collector may be told about the address, and the function has to return what was there.
/// </para>
/// </remarks>
internal static class Arm64AtomicExchange
{
	private const int MaximumInstructions = 24;
	private const int RegisterCount = 31;
	private const int FirstPreserved = 19;
	private const int FramePointer = 29;
	private const int Link = 30;

	// What a register holds if it is no number that is known.
	private const long Address = -1;
	private const long Replacement = -2;
	private const long Expected = -3;
	private const long Previous = -4;

	/// <summary>
	/// Whether the function at an address is this one.
	/// </summary>
	/// <param name="code">The code of the image.</param>
	/// <param name="address">The address.</param>
	/// <param name="isWriteBarrier">Whether a function tells the garbage collector about an address and does nothing else.</param>
	public static bool IsMatch(CodeRunReader code, ulong address, Func<ulong, bool> isWriteBarrier)
	{
		int count = 0;
		while (Read(code, address) is { } start && IsFrame(start))
		{
			address += Arm64Code.Size;
			if (++count == MaximumInstructions)
			{
				return false;
			}
		}
		if (Read(code, address) is not { Operation: Arm64Operation.LoadExclusive, Rn: 0 } load || load.Get(30, 2) != 3 || load.Rd is <= 2 or > Link
			|| Read(code, address + 4) is not { Operation: Arm64Operation.AddShifted, Is64Bit: true, Rd: Arm64Code.StackPointerOrZero } compare || compare.Get(29, 2) != 3
			|| compare.Get(10, 6) != 0 || compare.Rn != load.Rd || compare.Rm != 2
			|| Read(code, address + 8) is not { Operation: Arm64Operation.JumpIf, Condition: Arm64Condition.NotEqual } leave
			|| Read(code, address + 12) is not { Operation: Arm64Operation.StoreExclusive, Rn: 0, Rd: 1 } store || store.Get(30, 2) != 3 || store.Rm is <= 2 or > Link || store.Rm == load.Rd
			|| Read(code, address + 16) is not { Operation: Arm64Operation.JumpIfZero } again || again.Get(24, 1) != 1 || again.Rd != store.Rm || again.Target != address)
		{
			return false;
		}
		return ReturnsPrevious(code, address + 20, load.Rd, store.Rm, true, isWriteBarrier) && ReturnsPrevious(code, leave.Target, load.Rd, store.Rm, false, isWriteBarrier);
	}

	/// <summary>
	/// Follows the code behind the loop.
	/// </summary>
	/// <param name="code">The code of the image.</param>
	/// <param name="address">Where it starts.</param>
	/// <param name="previous">The register that has what was there.</param>
	/// <param name="status">The register that the loop has used for something else.</param>
	/// <param name="isExchanged">Whether the reference was the expected one.</param>
	/// <param name="isWriteBarrier">Whether a function tells the garbage collector about an address and does nothing else.</param>
	private static bool ReturnsPrevious(CodeRunReader code, ulong address, int previous, int status, bool isExchanged, Func<ulong, bool> isWriteBarrier)
	{
		long?[] registers = new long?[RegisterCount];
		HashSet<int> changed = [];
		registers[0] = Address;
		registers[1] = Replacement;
		registers[2] = Expected;
		Set(previous, Previous);
		Set(status, null);
		bool? isZero = null;
		bool hasBarrier = false;
		bool hasCall = false;
		for (int i = 0; i < MaximumInstructions && Read(code, address) is { } step; i++)
		{
			address += Arm64Code.Size;
			switch (step.Operation)
			{
				case Arm64Operation.Barrier:
					hasBarrier = true;
					break;
				case Arm64Operation.Unknown when IsClear(step.Word):
					break;
				case Arm64Operation.Jump:
					address = step.Target;
					break;
				case Arm64Operation.MoveZero when step.Get(21, 2) == 0:
					Set(step.Rd, step.Get(5, 16));
					break;
				case Arm64Operation.Or when step.Rn == Arm64Code.StackPointerOrZero && step.Get(21, 3) == 0 && step.Get(10, 6) == 0:
					long? copied = step.Rm == Arm64Code.StackPointerOrZero ? 0 : registers[step.Rm];
					Set(step.Rd, step.Is64Bit || copied >= 0 ? copied : null);
					break;
				case Arm64Operation.AddImmediate when step.Get(29, 2) == 3 && step.Rd == Arm64Code.StackPointerOrZero && step.Rn != Arm64Code.StackPointerOrZero && step.AddedImmediate == 0:
					isZero = registers[step.Rn] is >= 0 and long number ? number == 0 : null;
					break;
				case Arm64Operation.Select when isZero is { } zero && step.Is64Bit && step.Condition is Arm64Condition.Equal or Arm64Condition.NotEqual:
					int chosen = zero == step.Condition is Arm64Condition.Equal ? step.Rn : step.Rm;
					Set(step.Rd, chosen == Arm64Code.StackPointerOrZero ? 0 : registers[chosen]);
					break;
				case Arm64Operation.Call when hasBarrier && !hasCall && registers[0] == Address && isWriteBarrier(step.Target):
					hasCall = true;
					isZero = null;
					Array.Clear(registers, 0, FirstPreserved);
					changed.Add(Link);
					break;
				case Arm64Operation.Load or Arm64Operation.LoadPair when step.Rn == Arm64Code.StackPointerOrZero && !step.IsVectorAccess:
					Restore(step.Rd);
					if (step.Operation is Arm64Operation.LoadPair)
					{
						Restore(step.Ra);
					}
					break;
				case Arm64Operation.Return when step.Rn == Link:
					return hasBarrier && changed.Count == 0 && (registers[0] == Previous || (isExchanged && registers[0] == Expected));
				default:
					if (!IsFrame(step))
					{
						return false;
					}
					break;
			}
		}
		return false;

		void Set(int register, long? value)
		{
			if (register != Arm64Code.StackPointerOrZero)
			{
				registers[register] = value;
				if (register >= FirstPreserved)
				{
					changed.Add(register);
				}
			}
		}

		void Restore(int register)
		{
			Set(register, null);
			changed.Remove(register);
		}
	}

	/// <summary>
	/// Whether an instruction only saves registers on the stack or moves the stack pointer.
	/// </summary>
	private static bool IsFrame(in Arm64Code step)
	{
		return step.Rn == Arm64Code.StackPointerOrZero && step.Operation switch
		{
			Arm64Operation.Store or Arm64Operation.StorePair => true,
			Arm64Operation.AddImmediate => step.Get(29, 1) == 0 && step.Rd is Arm64Code.StackPointerOrZero or FramePointer,
			_ => false,
		};
	}

	/// <summary>
	/// Whether a word is <c>clrex</c>, which ends the attempt of the processor to notice other writers.
	/// </summary>
	private static bool IsClear(uint word)
	{
		return (word & 0xFFFFF0FF) == 0xD503305F;
	}

	private static Arm64Code? Read(CodeRunReader code, ulong address)
	{
		return code.Read(address).Instructions is [Arm64Instruction instruction, ..] ? instruction.Value : null;
	}
}
