using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the function that exchanges a reference if it still is the expected one.
/// </summary>
/// <remarks>
/// It gets an address, the new reference and the expected one, and returns what was there. All of that is a single instruction of the
/// processor, so the function consists of three instructions. Since Unity 2020 generated code calls a managed method instead.
/// </remarks>
internal static class AtomicExchange
{
	/// <summary>
	/// Whether the function at an address is this one.
	/// </summary>
	/// <param name="code">The code of the image.</param>
	/// <param name="address">The address.</param>
	/// <param name="arguments">The registers that pass the arguments.</param>
	public static bool IsMatch(CodeRunReader code, ulong address, ImmutableArray<NativeRegister> arguments)
	{
		return code.Read(address) is
			{
				End: CodeRunEnd.Return,
				Instructions: [X86Instruction { Value: Instruction move }, X86Instruction { Value: Instruction exchange }, X86Instruction { Value: { OpCount: 0 } }]
			}
			&& move is { Mnemonic: Mnemonic.Mov, Op0Register: Register.RAX, Op1Kind: OpKind.Register } && move.Op1Register == arguments[2]
			&& exchange is { Code: Code.Cmpxchg_rm64_r64, HasLockPrefix: true, Op0Kind: OpKind.Memory, MemoryIndex: Register.None, MemoryDisplacement64: 0, SegmentPrefix: Register.None }
			&& exchange.MemoryBase == arguments[0] && exchange.Op1Register == arguments[1];
	}
}
