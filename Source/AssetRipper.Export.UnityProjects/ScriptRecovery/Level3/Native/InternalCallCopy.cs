using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A copy of a function of the runtime that is in the code of its caller.
/// </summary>
/// <param name="Function">The function.</param>
/// <param name="Range">All instructions of the copy.</param>
/// <param name="Calls">The calls in it, in order.</param>
/// <param name="Variable">The distance of its only variable from the stack pointer.</param>
/// <param name="Bytes">The instructions that take its place. They call the function.</param>
internal sealed record InternalCallCopy(X86InternalCall Function, CodeRange Range, ImmutableArray<CodeRange> Calls, ulong Variable, ImmutableArray<byte> Bytes);
