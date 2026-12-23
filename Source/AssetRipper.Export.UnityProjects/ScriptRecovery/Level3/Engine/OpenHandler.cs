using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A handler of a body that runs at some moment, and what it does when it ends.
/// </summary>
/// <param name="Region">The number of the <c>try</c> block that it belongs to.</param>
/// <param name="Clause">The number of the handler among those of the block.</param>
/// <param name="Exception">
/// The exception that a <c>catch</c> has caught, or that goes on after a <c>finally</c> block. Null if the <c>finally</c> block runs
/// because control has left the <c>try</c> block. A cut point can also leave it out for a <c>catch</c>, which says that nothing is known
/// about the exception.
/// </param>
/// <param name="Target">The index of the instruction where control goes after the <c>finally</c> block in that case, otherwise -1.</param>
internal sealed record OpenHandler(int Region, int Clause, Term? Exception, int Target = -1);
