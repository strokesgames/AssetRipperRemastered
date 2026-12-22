using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The method that a call through a pointer reaches.
/// </summary>
/// <param name="Method">The method that C# names, which is the one that introduced the entry of the table, or the <c>Invoke</c> of a delegate.</param>
/// <param name="Arguments">One term per IL argument.</param>
/// <param name="IsVirtual">Whether the type of the object decides which override runs.</param>
/// <param name="Evidence">What names the method.</param>
internal sealed record IndirectCallee(ManagedMethod Method, ImmutableArray<Term> Arguments, bool IsVirtual, CalleeEvidence Evidence);
