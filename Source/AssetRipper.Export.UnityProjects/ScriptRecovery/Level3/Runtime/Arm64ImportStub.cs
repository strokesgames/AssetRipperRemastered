using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the code with which linkers call a function of another library on ARM64.
/// </summary>
/// <remarks>
/// It is always the same: <c>adrp x16</c>, <c>ldr x17, [x16, #offset]</c>, <c>add x16, x16, #offset</c>, <c>br x17</c>, sometimes with a mark for
/// branch protection in front. The loader has put the address of the function where <c>x17</c> comes from.
/// </remarks>
internal static class Arm64ImportStub
{
	private const int AddressRegister = 16;
	private const int TargetRegister = 17;

	/// <summary>
	/// The address of the pointer to the function, or null if the instructions are something else.
	/// </summary>
	public static ulong? FindPointer(IReadOnlyList<NativeInstruction> instructions)
	{
		Arm64Code[] code = [.. instructions.OfType<Arm64Instruction>().Select(i => i.Value).SkipWhile(c => c.Operation is Arm64Operation.Hint)];
		return code is
			[
				{ Operation: Arm64Operation.PageAddress, Rd: AddressRegister } page,
				{ Operation: Arm64Operation.Load, Rd: TargetRegister, Rn: AddressRegister, AccessSize: 8, IsVectorAccess: false, Addressing: Arm64Addressing.Offset } load,
				{ Operation: Arm64Operation.AddImmediate, Rd: AddressRegister, Rn: AddressRegister },
				{ Operation: Arm64Operation.JumpToRegister, Rn: TargetRegister },
			]
			? page.Target + (ulong)load.Offset
			: null;
	}
}
