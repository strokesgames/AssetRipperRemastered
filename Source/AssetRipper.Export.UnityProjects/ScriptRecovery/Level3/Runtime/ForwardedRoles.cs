using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the roles of functions that only pass their arguments on to one of the <see cref="RuntimeFunctions"/>.
/// </summary>
/// <remarks>
/// Every path through the function is looked at, so a function that does anything else besides has no role.
/// </remarks>
internal sealed class ForwardedRoles
{
	private readonly NativeTracer tracer;
	private readonly RuntimeFunctions functions;
	private readonly NativeRegister first;
	private readonly NativeRegister second;

	public ForwardedRoles(NativeTracer tracer, RuntimeFunctions functions)
	{
		this.tracer = tracer;
		this.functions = functions;
		first = tracer.ArgumentRegisters[0];
		second = tracer.ArgumentRegisters[1];
	}

	/// <summary>
	/// The role of a function, or null if this class cannot tell.
	/// </summary>
	public HelperRole? Find(ulong address)
	{
		if (functions.Find(address) is { } function)
		{
			return GetRole(function);
		}
		NativeFunctionTrace trace = tracer.Trace(address, functions.Contains, IsPossible);
		if (!trace.IsComplete)
		{
			return null;
		}
		ImmutableArray<NativePath> returning = [.. trace.ReturningPaths];
		if (returning is not [NativePath path] || path.Calls.ToArray() is not [NativeCall call] || functions.Find(call.Target) is not { } target
			|| !NativeFunctionTrace.IsEntry(call.Arguments[0], first))
		{
			return null;
		}
		bool isOnlyCall = trace.Paths.Length == 1 && path.Events.Length == 1;
		bool returnsResult = path.Value == call.Result;
		return target switch
		{
			RuntimeFunction.NewObject when isOnlyCall && returnsResult => HelperRole.AllocateObject,
			RuntimeFunction.NewArray when isOnlyCall && returnsResult && IsLength(trace.Terms, call.Arguments[1]) => HelperRole.AllocateArray,
			RuntimeFunction.BoxValue when isOnlyCall && returnsResult && NativeFunctionTrace.IsEntry(call.Arguments[1], second) => HelperRole.Box,
			RuntimeFunction.UnboxObject when isOnlyCall && returnsResult => HelperRole.Unbox,
			RuntimeFunction.IsAssignableFrom when isOnlyCall && returnsResult && NativeFunctionTrace.IsEntry(call.Arguments[1], second) => HelperRole.IsAssignableFrom,
			RuntimeFunction.GetTypeObject when isOnlyCall && returnsResult => HelperRole.GetTypeObject,
			RuntimeFunction.GetClass when isOnlyCall && returnsResult => HelperRole.GetClass,
			RuntimeFunction.InitializeClass when isOnlyCall && NativeFunctionTrace.IsWithoutResult(path) => HelperRole.InitializeClass,
			RuntimeFunction.WriteBarrier when isOnlyCall && NativeFunctionTrace.IsWithoutResult(path) => HelperRole.WriteBarrier,
			RuntimeFunction.ResolveInternalCall when returnsResult && IsCheckedResult(trace, path, call) => HelperRole.ResolveInternalCall,
			_ => null,
		};
	}

	/// <summary>
	/// Whether a function returns whether objects of a class can be used as another class, or passes both on to one that does.
	/// </summary>
	public bool IsClassTest(ulong address)
	{
		if (functions.Find(address) is { } function)
		{
			return function is RuntimeFunction.IsAssignableFrom;
		}
		return tracer.Trace(address, functions.Contains, IsPossible, 2).Paths is [{ End: NativePathEnd.Returns, Events: [NativeCall call] } path]
			&& functions.Find(call.Target) is RuntimeFunction.IsAssignableFrom
			&& NativeFunctionTrace.IsEntry(call.Arguments[0], first)
			&& NativeFunctionTrace.IsEntry(call.Arguments[1], second)
			&& path.Value == call.Result;
	}

	/// <summary>
	/// Whether a path hands over the first argument to one of the functions before anything else.
	/// </summary>
	/// <remarks>
	/// Only the check of a result can follow. The path on which the check fails does not return, and it can do anything else first.
	/// </remarks>
	private bool IsPossible(ReadOnlySpan<NativeEvent> events, NativePathEnd? end)
	{
		if (end is NativePathEnd.Unknown)
		{
			return false;
		}
		if (events.IsEmpty)
		{
			return end is null;
		}
		return events[0] is NativeCall call && functions.Find(call.Target) is { } target && NativeFunctionTrace.IsEntry(call.Arguments[0], first)
			&& (events.Length == 1 || target is RuntimeFunction.ResolveInternalCall);
	}

	private static HelperRole? GetRole(RuntimeFunction function)
	{
		return function switch
		{
			RuntimeFunction.NewObject => HelperRole.AllocateObject,
			RuntimeFunction.NewArray => HelperRole.AllocateArray,
			RuntimeFunction.BoxValue => HelperRole.Box,
			RuntimeFunction.InitializeClass => HelperRole.InitializeClass,
			RuntimeFunction.UnboxObject => HelperRole.Unbox,
			RuntimeFunction.IsAssignableFrom => HelperRole.IsAssignableFrom,
			RuntimeFunction.RaiseException => HelperRole.Throw,
			RuntimeFunction.ResolveInternalCall => HelperRole.ResolveInternalCall,
			RuntimeFunction.GetTypeObject => HelperRole.GetTypeObject,
			RuntimeFunction.GetClass => HelperRole.GetClass,
			RuntimeFunction.WriteBarrier => HelperRole.WriteBarrier,
			// Generated code calls a function around it that also throws if the class is broken.
			RuntimeFunction.PrepareClass => null,
			_ => throw new ArgumentOutOfRangeException(nameof(function), function, null),
		};
	}

	/// <summary>
	/// Whether a value is the length in the second argument, which generated code passes with 32 bits and the runtime takes with 64.
	/// </summary>
	private bool IsLength(TermFactory terms, Term value)
	{
		Term length = terms.Truncate(terms.Runtime(new EntryRegister(second), 64), 32);
		return NativeFunctionTrace.IsEntry(value, second) || value == terms.ZeroExtend(length, 64) || value == terms.SignExtend(length, 64);
	}

	/// <summary>
	/// Whether a function returns the result of its only call unless it is null, and otherwise throws.
	/// </summary>
	private static bool IsCheckedResult(NativeFunctionTrace trace, NativePath returning, NativeCall call)
	{
		Term isMissing = trace.Terms.IsZero(call.Result);
		return trace.Paths.Length == 1
			? returning.Events.Length == 1
			: returning.Events is [NativeCall, NativeCondition condition] && condition.Condition == trace.Terms.Not(isMissing)
				&& trace.Paths.Where(p => p != returning).All(p => p.Events is [NativeCall, NativeCondition other, ..] && other.Condition == isMissing);
	}
}
