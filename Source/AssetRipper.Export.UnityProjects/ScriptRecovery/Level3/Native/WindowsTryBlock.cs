using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// A <c>try</c> block with its only handler in the tables of a Windows function.
/// </summary>
/// <param name="Low">The first state that belongs to the block.</param>
/// <param name="High">The last state that belongs to the block. The next one is that of the handler.</param>
/// <param name="Type">The address of the description of the type that is caught, or 0 for all types.</param>
/// <param name="IsByReference">Whether the handler gets the address of what was thrown and no copy.</param>
/// <param name="CatchObject">The offset in the frame of the function where that goes, or 0 if the handler does not want it.</param>
/// <param name="Handler">The address of the handler.</param>
/// <param name="Continuations">The places where the function goes on, by the number that the handler returns, or nothing if the handler returns the address itself.</param>
internal sealed record WindowsTryBlock(int Low, int High, ulong Type, bool IsByReference, int CatchObject, ulong Handler, ImmutableArray<ulong> Continuations);
