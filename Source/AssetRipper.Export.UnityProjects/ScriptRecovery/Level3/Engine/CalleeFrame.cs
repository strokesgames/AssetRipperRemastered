using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The frame variables that the code of a method uses after the native compiler has put it into a caller.
/// </summary>
/// <param name="Method">The method.</param>
/// <param name="Variables">For each <see cref="FrameVariable"/> of the method, the number of the one of the caller that has its place.</param>
internal sealed record CalleeFrame(ManagedMethod Method, ImmutableArray<int> Variables);
