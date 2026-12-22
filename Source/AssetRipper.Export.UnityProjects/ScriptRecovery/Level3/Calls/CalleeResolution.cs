using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// The method that a call site calls.
/// </summary>
/// <param name="Method">The method.</param>
/// <param name="Arguments">One term per IL argument, as the method sees them.</param>
/// <param name="Evidence">Why it is this method and no other one at the same address. Never <see cref="CalleeEvidence.None"/>.</param>
internal sealed record CalleeResolution(ManagedMethod Method, ImmutableArray<Term> Arguments, CalleeEvidence Evidence);
