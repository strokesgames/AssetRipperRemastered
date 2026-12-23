using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the function that fills all metadata slots of a method at once, which the runtime had before metadata version 27.
/// </summary>
/// <remarks>
/// The function gets a number. Before anything else, it finds the table of lists in the metadata file, whose header says where the
/// table is, and reads the entry with that number: the start and the length of a list of slots. Nothing else in the runtime reads this
/// table. What the function does with the list is too large to follow. The callers prove the rest: the slots that a method uses must be
/// in its list.
/// </remarks>
internal static class MethodMetadataInitialization
{
	private const int EntrySize = 8;

	/// <summary>
	/// Whether the code of a function fits.
	/// </summary>
	/// <param name="tracer">Shows what the function does.</param>
	/// <param name="address">The address of the function.</param>
	/// <param name="position">The offset in the header of the metadata file where the offset of the table is.</param>
	public static bool IsMatch(NativeTracer tracer, ulong address, int position)
	{
		bool isMatch = false;
		tracer.Trace(address, _ => false, (events, end) =>
		{
			if (events.IsEmpty)
			{
				return end is null;
			}
			// All paths start with the same event, so it is enough to look at one of them.
			isMatch = events[0] switch
			{
				NativeCall { Target: not 0, Name: null } call => call.Arguments.Any(a => IsPartOfEntry(tracer, a, position)),
				NativeCondition condition => ReadsEntry(tracer, condition.Condition, position),
				_ => false,
			};
			return false;
		});
		return isMatch;
	}

	private static bool ReadsEntry(NativeTracer tracer, Term term, int position)
	{
		return IsPartOfEntry(tracer, term, position) || term.Arguments.Any(a => ReadsEntry(tracer, a, position));
	}

	/// <summary>
	/// Whether a value is the start or the length of the list with the number that the function gets.
	/// </summary>
	private static bool IsPartOfEntry(NativeTracer tracer, Term value, int position)
	{
		if (!NativeFunctionTrace.TryGetLoad(value, out LoadedValue? part) || part is not { Size: EntrySize / 2, Address: { Kind: TermKind.Linear, Arguments.Length: 3 } address }
			|| (address.Value != UInt128.Zero && address.Value != EntrySize / 2))
		{
			return false;
		}
		bool hasFile = false;
		bool hasTable = false;
		bool hasNumber = false;
		for (int i = 0; i < address.Arguments.Length; i++)
		{
			Term argument = address.Arguments[i];
			if (address.Factors[i] == EntrySize)
			{
				hasNumber = argument is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.Extract, Width: 32, Arguments: [Term number] } low] } && low.Value == UInt128.Zero
					&& NativeFunctionTrace.IsEntry(number, tracer.ArgumentRegisters[0]);
			}
			else if (address.Factors[i] == UInt128.One)
			{
				hasFile |= IsVariable(argument);
				hasTable |= argument is { Kind: TermKind.SignExtend or TermKind.ZeroExtend, Arguments: [{ Tag: LoadedValue { Size: 4 } offset }] }
					&& NativeFunctionTrace.TryGetOffset(offset.Address, out Term? header, out long found) && found == position && IsVariable(header);
			}
		}
		return hasFile && hasTable && hasNumber;
	}

	/// <summary>
	/// Whether a value is the pointer in a global variable.
	/// </summary>
	private static bool IsVariable(Term value)
	{
		return value.Tag is LoadedValue { Size: 8, Address.IsConstant: true };
	}
}
