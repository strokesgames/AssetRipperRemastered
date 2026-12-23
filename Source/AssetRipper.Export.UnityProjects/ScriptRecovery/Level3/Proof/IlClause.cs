using AsmResolver.DotNet;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A handler of a <c>try</c> block.
/// </summary>
/// <param name="Kind">What it is for.</param>
/// <param name="Start">The index of its first instruction.</param>
/// <param name="End">The index behind its last instruction.</param>
/// <param name="Type">The type of the exceptions that a <c>catch</c> wants, otherwise null.</param>
internal sealed record IlClause(IlClauseKind Kind, int Start, int End, ITypeDefOrRef? Type);
