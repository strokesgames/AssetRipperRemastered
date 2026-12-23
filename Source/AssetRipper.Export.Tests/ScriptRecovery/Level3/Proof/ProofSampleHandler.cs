using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// A handler of a sample.
/// </summary>
/// <param name="Kind">The kind of the handler.</param>
/// <param name="Type">The type of its exceptions, or null.</param>
/// <param name="Start">The index of the first instruction of the <c>try</c> block.</param>
/// <param name="End">The index behind the last one.</param>
/// <param name="HandlerStart">The index of the first instruction of the handler.</param>
/// <param name="HandlerEnd">The index behind the last one.</param>
internal sealed record ProofSampleHandler(CilExceptionHandlerType Kind, ManagedType? Type, int Start, int End, int HandlerStart, int HandlerEnd);
