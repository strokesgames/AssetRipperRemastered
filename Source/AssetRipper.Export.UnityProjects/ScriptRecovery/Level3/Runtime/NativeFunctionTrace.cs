using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The ways through a small native function, in terms of what it gets.
/// </summary>
/// <param name="Terms">The factory of all terms of the trace.</param>
/// <param name="Paths">The paths. There are none if the function has more than can be followed.</param>
internal sealed record NativeFunctionTrace(TermFactory Terms, ImmutableArray<NativePath> Paths)
{
	/// <summary>
	/// The register in which functions return integers and addresses. It has the same number on both processors.
	/// </summary>
	private static readonly NativeRegister Result = NativeRegister.General(0);

	/// <summary>
	/// Whether every path is known to its end.
	/// </summary>
	public bool IsComplete => !Paths.IsEmpty && Paths.All(p => p.End is not NativePathEnd.Unknown);

	/// <summary>
	/// The paths on which the function returns.
	/// </summary>
	public IEnumerable<NativePath> ReturningPaths => Paths.Where(p => p.End is NativePathEnd.Returns);

	/// <summary>
	/// Whether a term is exactly what a register held on entry.
	/// </summary>
	public static bool IsEntry(Term term, NativeRegister register)
	{
		return term.Tag is EntryRegister entry && entry.Register == register;
	}

	/// <summary>
	/// Whether a path of a function that returns nothing can end with a value in the register for results.
	/// </summary>
	/// <remarks>
	/// Such a function leaves the register as it was, or as a call left it. Anything else is a result, and a function with a result does
	/// more than one without. On ARM64 the register also has the first argument, so a function that returns it cannot be told from one
	/// without a result. The lifter does not use what such a function leaves there.
	/// </remarks>
	public static bool IsWithoutResult(NativePath path)
	{
		return path.Value is null
			|| path.Value.Kind is TermKind.Undefined
			|| IsEntry(path.Value, Result)
			|| path.Value.Tag is CallOutcome;
	}

	/// <summary>
	/// Splits an address into what a register held on entry and a constant offset.
	/// </summary>
	public static bool TryGetEntryOffset(Term address, NativeRegister register, out long offset)
	{
		return TryGetOffset(address, out Term? start, out offset) && IsEntry(start, register);
	}

	/// <summary>
	/// Splits an address into another value and a constant offset, which is 0 for anything that is not a sum.
	/// </summary>
	public static bool TryGetOffset(Term address, [NotNullWhen(true)] out Term? start, out long offset)
	{
		start = null;
		offset = 0;
		if (address.Width != 64 || address.IsConstant)
		{
			return false;
		}
		if (address.Kind is not TermKind.Linear)
		{
			start = address;
			return true;
		}
		if (address.Arguments.Length != 1 || address.Factors[0] != UInt128.One)
		{
			return false;
		}
		start = address.Arguments[0];
		offset = unchecked((long)(ulong)address.Value);
		return true;
	}

	/// <summary>
	/// Whether a term is a value read from memory, and what is known about it.
	/// </summary>
	/// <remarks>
	/// Looks through a widening with zeros, which is how small fields are read.
	/// </remarks>
	public static bool TryGetLoad(Term term, [NotNullWhen(true)] out LoadedValue? load)
	{
		if (term.Kind is TermKind.ZeroExtend)
		{
			term = term.Arguments[0];
		}
		load = term.Tag as LoadedValue;
		return load is not null;
	}
}
