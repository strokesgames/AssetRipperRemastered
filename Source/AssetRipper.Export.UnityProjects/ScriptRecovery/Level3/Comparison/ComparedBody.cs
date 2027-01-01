using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// One of two bodies that are compared.
/// </summary>
/// <param name="Body">The body.</param>
/// <param name="IsOriginal">Whether the code is original code, so that a call of a method on null fails like in the source.</param>
/// <param name="Locals">The types of the locals.</param>
/// <param name="ZeroFields">The fields that are certainly zero at the start, because the body belongs to a constructor.</param>
/// <param name="Entry">Where the method goes on, or null if it is no iterator.</param>
internal sealed record ComparedBody(CilMethodBody Body, bool IsOriginal, ImmutableArray<ManagedType> Locals, ImmutableArray<ManagedField> ZeroFields, StateMachineEntry? Entry = null);
