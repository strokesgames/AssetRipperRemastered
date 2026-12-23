using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds out which exception a function of the runtime throws.
/// </summary>
/// <remarks>
/// The runtime looks up an exception class by its namespace and name, creates an object and raises it. The proof goes backwards: the
/// function must end in raising an object on every path, and the object must come from a call that got <c>"System"</c> and the
/// name of the class. A name that only occurs somewhere in the code proves nothing, because nearly every function can throw something.
/// Nothing else may happen on the way, because compilers also move the ends of methods away, and such a piece of code can do some of
/// the method's work before it throws.
/// </remarks>
internal sealed class ExceptionNames
{
	private const int MaximumDepth = 6;
	private const int MaximumNameLength = 64;
	private const int MaximumCreationPaths = 4;
	private const string ExceptionNamespace = "System";
	private const string ExceptionSuffix = "Exception";

	private readonly ConcurrentDictionary<(ulong Address, int Depth), string?> thrown = new();
	private readonly ConcurrentDictionary<(ulong Address, int Depth), bool> throwing = new();
	private readonly INativeImage image;
	private readonly ICatchTable catches;
	private readonly NativeTracer tracer;
	private readonly NoReturnAnalysis returns;
	private readonly RuntimeFunctions functions;
	private readonly Func<ulong, bool> isManaged;

	/// <param name="image">The image, in which the names are.</param>
	/// <param name="catches">Tells functions apart.</param>
	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="returns">Tells which functions do not return.</param>
	/// <param name="functions">The functions inside the runtime.</param>
	/// <param name="isManaged">Whether an address belongs to a managed method.</param>
	public ExceptionNames(INativeImage image, ICatchTable catches, NativeTracer tracer, NoReturnAnalysis returns, RuntimeFunctions functions, Func<ulong, bool> isManaged)
	{
		this.image = image;
		this.catches = catches;
		this.tracer = tracer;
		this.returns = returns;
		this.functions = functions;
		this.isManaged = isManaged;
	}

	/// <summary>
	/// The name without namespace of the exception that a function throws whenever it is called, or null.
	/// </summary>
	public string? FindThrown(ulong address)
	{
		return returns.NeverReturns(address) ? FindThrown(address, MaximumDepth) : null;
	}

	/// <summary>
	/// The name without namespace of the exception that a function creates and returns whenever it is called, or null.
	/// </summary>
	/// <remarks>
	/// Nothing but the creation may happen. A function with other effects would lose them if a call of it were taken for a part of a
	/// <c>throw</c>. Older versions of the runtime also look for the constructor and call it, and what they test for that makes no
	/// difference to the object.
	/// </remarks>
	public string? FindCreated(ulong address)
	{
		NativeFunctionTrace trace = tracer.Trace(address, IsOtherFunction, CanCreate, MaximumCreationPaths + 1);
		return trace.IsComplete ? FindCommon(trace.Paths.Select(p => p.Value is { } value ? FindName(p, value, MaximumDepth) : null)) : null;
	}

	/// <summary>
	/// Whether a path does nothing but call native functions and test something.
	/// </summary>
	private bool CanCreate(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		foreach (NativeEvent action in events)
		{
			if (action is not (NativeCondition or NativeCall { Target: not 0 }) || (action is NativeCall call && isManaged(call.Target)))
			{
				return false;
			}
		}
		return end is null or NativePathEnd.Returns;
	}

	private string? FindThrown(ulong address, int depth)
	{
		if (depth == 0)
		{
			return null;
		}
		if (!thrown.TryGetValue((address, depth), out string? name))
		{
			NativeFunctionTrace trace = tracer.Trace(address, IsOtherFunction, CanThrow);
			name = trace.IsComplete && !trace.ReturningPaths.Any() ? FindCommon(trace.Paths.Select(path => FindThrown(path, depth))) : null;
			thrown.TryAdd((address, depth), name);
		}
		return name;
	}

	/// <summary>
	/// Whether a path only tests and calls something and ends with a call that does not return.
	/// </summary>
	private static bool CanThrow(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		foreach (NativeEvent action in events)
		{
			if (action is not (NativeCondition or NativeCall { Target: not 0 }))
			{
				return false;
			}
		}
		return end is null || (end is NativePathEnd.NeverReturns && events is [.., NativeCall { Name: null }]);
	}

	private string? FindThrown(NativePath path, int depth)
	{
		if (path.Events is not [.. { } before, NativeCall { Target: not 0, Name: null } last])
		{
			return null;
		}
		if (!ThrowsArgument(last.Target, depth - 1))
		{
			return before.All(e => IsHarmless(e, null)) ? FindThrown(last.Target, depth - 1) : null;
		}
		Term exception = last.Arguments[0];
		return before.All(e => IsHarmless(e, exception)) ? FindName(path, exception, depth) : null;
	}

	/// <summary>
	/// Whether something that happens before an exception is thrown has no effect outside of the function.
	/// </summary>
	/// <param name="action">What happens.</param>
	/// <param name="exception">The exception, whose creation is part of throwing it, or null.</param>
	private bool IsHarmless(NativeEvent action, Term? exception)
	{
		return action is NativeCondition
			|| (action is NativeCall { Target: not 0 } call && (call.Result == exception || (IsOwnVariable(call.ResultBuffer ?? call.Arguments[0]) && !isManaged(call.Target))));
	}

	/// <summary>
	/// Whether a term is the address of a variable in the function's own stack frame, for example of the message that it writes.
	/// </summary>
	/// <remarks>
	/// The end of a method that was moved away has no frame of its own. It uses the one of the method, which is not below the stack
	/// pointer it starts with.
	/// </remarks>
	private static bool IsOwnVariable(Term address)
	{
		return NativeFunctionTrace.TryGetOffset(address, out Term? start, out long offset) && start.Kind is TermKind.StackPointer && offset < 0;
	}

	/// <summary>
	/// Whether a function throws the exception object in its first argument whenever it is called.
	/// </summary>
	public bool ThrowsArgument(ulong address)
	{
		return returns.NeverReturns(address) && ThrowsArgument(address, MaximumDepth);
	}

	private bool ThrowsArgument(ulong address, int depth)
	{
		if (functions.Find(address) is RuntimeFunction.RaiseException)
		{
			return true;
		}
		if (depth == 0)
		{
			return false;
		}
		if (!throwing.TryGetValue((address, depth), out bool result))
		{
			NativeFunctionTrace trace = tracer.Trace(address, IsOtherFunction, CanThrowArgument);
			result = trace.IsComplete && !trace.ReturningPaths.Any() && trace.Paths.All(path => path.Events is [.., NativeCall { Target: not 0, Name: null } last]
				&& NativeFunctionTrace.IsEntry(last.Arguments[0], tracer.ArgumentRegisters[0])
				&& path.Events.SkipLast(1).All(OnlyChangesArgument)
				&& ThrowsArgument(last.Target, depth - 1));
			throwing.TryAdd((address, depth), result);
		}
		return result;
	}

	/// <summary>
	/// Whether everything on a path can be about the object in the first argument, up to a call that does not return.
	/// </summary>
	private bool CanThrowArgument(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		foreach (NativeEvent action in events)
		{
			// What the called functions do is only looked at if the rest fits.
			bool isPossible = action is NativeCall { Target: not 0 } call
				? NativeFunctionTrace.TryGetEntryOffset(call.Arguments[0], tracer.ArgumentRegisters[0], out _)
				: action is NativeStore && OnlyChangesArgument(action);
			if (!isPossible)
			{
				return false;
			}
		}
		return end is null or NativePathEnd.NeverReturns;
	}

	/// <summary>
	/// Whether something that happens before the exception is thrown concerns only the exception object: the runtime removes what is
	/// left in it from the last time it was thrown.
	/// </summary>
	private bool OnlyChangesArgument(NativeEvent action)
	{
		return action switch
		{
			NativeStore store => NativeFunctionTrace.TryGetEntryOffset(store.Address, tracer.ArgumentRegisters[0], out long offset) && offset > 0 && store.Value.IsZero,
			NativeCall { Target: not 0 } call => NativeFunctionTrace.TryGetEntryOffset(call.Arguments[0], tracer.ArgumentRegisters[0], out long offset) && offset > 0
				&& ClearsArgument(call.Target),
			_ => false,
		};
	}

	/// <summary>
	/// Whether all that a function does is to store zero at the address in its first argument.
	/// </summary>
	private bool ClearsArgument(ulong address)
	{
		return tracer.Trace(address, functions.Contains, OnlyClears, 1).Paths is [_];

		bool OnlyClears(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
		{
			foreach (NativeEvent action in events)
			{
				bool isClearing = action is NativeStore store ? store.Value.IsZero && NativeFunctionTrace.IsEntry(store.Address, tracer.ArgumentRegisters[0])
					: action is NativeCall call && functions.Find(call.Target) is RuntimeFunction.WriteBarrier;
				if (!isClearing)
				{
					return false;
				}
			}
			return end is null or NativePathEnd.Returns;
		}
	}

	/// <summary>
	/// The name of the exception object that a function returns, or null.
	/// </summary>
	private string? FindReturned(ulong address, int depth)
	{
		if (depth == 0)
		{
			return null;
		}
		NativeFunctionTrace trace = tracer.Trace(address, IsOtherFunction, CallsOnlyNativeFunctions);
		return trace.IsComplete ? FindCommon(trace.ReturningPaths.Select(path => FindName(path, path.Value!, depth))) : null;
	}

	/// <summary>
	/// Whether a path can be followed and calls no managed method.
	/// </summary>
	private bool CallsOnlyNativeFunctions(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		foreach (NativeEvent action in events)
		{
			if (action is NativeCall call && (call.Target == 0 || isManaged(call.Target)))
			{
				return false;
			}
		}
		return end is not NativePathEnd.Unknown;
	}

	/// <summary>
	/// The name of the class of a value: an exception object, or the class itself.
	/// </summary>
	private string? FindName(NativePath path, Term value, int depth)
	{
		if (value.Tag is not CallOutcome outcome || path.Events[outcome.Position] is not NativeCall call)
		{
			return null;
		}
		if (functions.Find(call.Target) is RuntimeFunction.NewObject)
		{
			return FindName(path, call.Arguments[0], depth);
		}
		for (int i = 0; i + 1 < call.Arguments.Length; i++)
		{
			if (ReadText(call.Arguments[i]) == ExceptionNamespace && ReadText(call.Arguments[i + 1]) is { } name && name.EndsWith(ExceptionSuffix, StringComparison.Ordinal))
			{
				return name;
			}
		}
		return call is { Target: not 0, Name: null } ? FindReturned(call.Target, depth - 1) : null;
	}

	/// <summary>
	/// Reads the text at a constant address.
	/// </summary>
	private string? ReadText(Term address)
	{
		if (!address.IsConstant || address.IsZero)
		{
			return null;
		}
		Span<byte> bytes = stackalloc byte[MaximumNameLength];
		for (int length = 0; length < bytes.Length; length++)
		{
			ulong position = (ulong)address.Value + (ulong)length;
			if (!image.IsReadOnly(position, 1) || !image.TryRead(position, bytes.Slice(length, 1)))
			{
				return null;
			}
			if (bytes[length] == 0)
			{
				return Encoding.ASCII.GetString(bytes[..length]);
			}
		}
		return null;
	}

	/// <summary>
	/// Whether a jump goes to the start of another function, so that its arguments can be seen.
	/// </summary>
	private bool IsOtherFunction(ulong address)
	{
		return functions.Contains(address) || (catches.TryGetHandlers(address, out ulong function, out _) && function == address);
	}

	/// <summary>
	/// The name if all paths have the same one.
	/// </summary>
	private static string? FindCommon(IEnumerable<string?> names)
	{
		string?[] different = [.. names.Distinct(StringComparer.Ordinal)];
		return different is [{ } name] ? name : null;
	}
}
