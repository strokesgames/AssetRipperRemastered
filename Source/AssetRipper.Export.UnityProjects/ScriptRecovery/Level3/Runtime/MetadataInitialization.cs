using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the function that replaces the reference in a metadata slot by a pointer.
/// </summary>
/// <remarks>
/// The function gets the address of a slot. It reads the eight bytes there and looks at the lowest bit, which only a reference has.
/// If the bit is clear, the slot already holds a pointer, and the function returns it without doing anything else. What it does with a
/// reference is too large to follow. The callers prove the rest: whatever they pass is the address of a slot.
/// </remarks>
internal static class MetadataInitialization
{
	private const int MaximumDepth = 4;

	/// <summary>
	/// Whether the code of a function fits.
	/// </summary>
	public static bool IsMatch(NativeTracer tracer, ulong address)
	{
		ulong current = address;
		for (int i = 0; i < MaximumDepth; i++)
		{
			NativeFunctionTrace trace = tracer.Trace(current, _ => false);
			if (trace.Paths.Any(p => ReturnsPointer(tracer, trace.Terms, p)))
			{
				return true;
			}
			// A function that calls another one with the same slot, and waits until other threads see the pointer.
			if (trace.Paths is not [{ End: NativePathEnd.Returns, Events: [NativeCall { Target: not 0, Name: null } call, .. { } rest] }]
				|| rest.Any(e => e is not NativeBarrier) || !NativeFunctionTrace.IsEntry(call.Arguments[0], tracer.ArgumentRegisters[0]))
			{
				return false;
			}
			current = call.Target;
		}
		return false;
	}

	/// <summary>
	/// Whether a path returns the content of the slot because its lowest bit is clear.
	/// </summary>
	private static bool ReturnsPointer(NativeTracer tracer, TermFactory terms, NativePath path)
	{
		Term slot = terms.Runtime(new EntryRegister(tracer.ArgumentRegisters[0]), 64);
		Term content = terms.Runtime(new LoadedValue(slot, 8, 0), 64);
		return path.End is NativePathEnd.Returns
			&& path.Value == content
			&& path.Events.Where(e => e is not NativeBarrier).ToArray() is [NativeCondition condition]
			&& condition.Condition == terms.IsZero(terms.Extract(content, 0, 1));
	}
}
