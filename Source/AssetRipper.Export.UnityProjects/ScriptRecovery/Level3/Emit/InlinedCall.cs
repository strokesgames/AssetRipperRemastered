using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A call of a method whose code the native compiler put into the caller, so that the machine code has no such call.
/// </summary>
/// <remarks>
/// The writer looks for these instructions and lists them in <see cref="Witness.InlinedCalls"/>.
/// </remarks>
internal sealed class InlinedCall : CilInstruction
{
	/// <summary>
	/// The variables of the native frame that the code of the method uses.
	/// </summary>
	public ImmutableArray<CalleeFrame> Frames { get; }

	public InlinedCall(CilOpCode opCode, IMethodDescriptor method, ImmutableArray<CalleeFrame> frames = default) : base(opCode, method)
	{
		Frames = frames.IsDefault ? [] : frames;
	}
}
