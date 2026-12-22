using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The call of a constructor of a class on an object that exists already, as <c>base(...)</c> and <c>this(...)</c> do it.
/// </summary>
/// <param name="Method">The constructor.</param>
/// <param name="Arguments">The arguments, starting with the object.</param>
/// <param name="EffectCount">The number of effects before the call.</param>
/// <param name="HasBranchBefore">Whether the instruction is reached only on some paths, or after a jump.</param>
internal sealed record IlConstructorCall(ManagedMethod Method, ImmutableArray<Term> Arguments, int EffectCount, bool HasBranchBefore);
