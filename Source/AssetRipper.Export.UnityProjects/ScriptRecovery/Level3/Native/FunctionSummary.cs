using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// What a compiler can find out about the exceptions of a function by looking at its own code.
/// </summary>
/// <param name="CanUnwind">Whether it calls something that throws C++ exceptions, or something that is not known until it runs.</param>
/// <param name="HasDivision">Whether it divides by a number that may be zero.</param>
/// <param name="Callees">The managed methods it calls directly.</param>
internal sealed record FunctionSummary(bool CanUnwind, bool HasDivision, ImmutableArray<ulong> Callees);
