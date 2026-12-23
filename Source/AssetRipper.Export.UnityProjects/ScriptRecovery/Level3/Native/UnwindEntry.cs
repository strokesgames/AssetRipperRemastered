using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The unwind information of one function.
/// </summary>
/// <param name="Ranges">
/// The code of the function, starting with the range of its entry. The compiler can move rarely used parts elsewhere, and they are
/// only included if the information connects them.
/// </param>
/// <param name="HasHandler">
/// Whether any part has an exception or termination handler. On Windows that is flag 1 or 2 in the <c>.xdata</c> of the part or of an
/// entry it is chained to; for ELF it is a pointer to language-specific data that is not zero.
/// </param>
/// <param name="Information">
/// The address of what the function has to say about its handlers, for an <see cref="IHandlerTable"/>: the <c>.xdata</c> of its first
/// part, or the language-specific data. Zero if there is none.
/// </param>
internal sealed record UnwindEntry(ImmutableArray<CodeRange> Ranges, bool HasHandler, ulong Information = 0);
