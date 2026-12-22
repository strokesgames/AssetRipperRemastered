using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A call of a method whose code the native compiler put into the caller, so that the machine code has no such call.
/// </summary>
/// <remarks>
/// The writer looks for these instructions and lists them in <see cref="Witness.InlinedCalls"/>.
/// </remarks>
internal sealed class InlinedCall : CilInstruction
{
	public InlinedCall(CilOpCode opCode, IMethodDescriptor method) : base(opCode, method)
	{
	}
}
