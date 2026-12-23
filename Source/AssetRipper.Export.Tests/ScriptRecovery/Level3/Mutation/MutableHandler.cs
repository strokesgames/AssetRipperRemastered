using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Mutation;

/// <summary>
/// A handler whose borders are indices of instructions. Those of the ends are behind the last instruction.
/// </summary>
internal sealed record MutableHandler(CilExceptionHandlerType Kind, ITypeDefOrRef? Type, int Start, int End, int HandlerStart, int HandlerEnd)
{
	/// <summary>
	/// The same handler after instructions were moved.
	/// </summary>
	public MutableHandler Move(Func<int, int> move)
	{
		return new MutableHandler(Kind, Type, move(Start), move(End), move(HandlerStart), move(HandlerEnd));
	}
}
