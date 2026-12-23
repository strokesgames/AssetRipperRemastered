using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Handlers;

/// <summary>
/// A handler of the machine code that does the same as another one, so that the source has only one.
/// </summary>
/// <param name="Handler">The number of the block where it starts.</param>
/// <param name="Other">The number of the block where the other one starts.</param>
/// <param name="Values">What each parameter of the other one is, in the terms of this handler, or null if nothing uses it.</param>
internal sealed record EqualHandler(int Handler, int Other, ImmutableArray<Term?> Values);
