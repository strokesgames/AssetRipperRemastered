using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes functions that have a copy of the code that prepares a class, where others call the function for it.
/// </summary>
/// <remarks>
/// <para>
/// That function is short in some versions of the runtime: it looks at a flag of the class and, if the flag is not set, takes a lock and
/// calls the function that does the work. A native compiler puts such code into some of its callers and lets the others call it.
/// </para>
/// <para>
/// A copy does the same on every path: it tests the same things of the class, and it calls the same functions in the same order with the
/// same arguments. A call of the function stands in the place of the copy then.
/// </para>
/// </remarks>
internal sealed class ClassPreparationCopies
{
	private readonly NativeTracer tracer;

	/// <summary>
	/// The address of the function that is copied.
	/// </summary>
	public ulong Original { get; }

	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="original">The address of the function that is copied.</param>
	public ClassPreparationCopies(NativeTracer tracer, ulong original)
	{
		this.tracer = tracer;
		Original = original;
	}

	/// <summary>
	/// Whether a function does everything first that the original does, whatever comes after that.
	/// </summary>
	public bool IsAtStart(ulong address)
	{
		if (address == Original || TraceOriginal() is not { } original)
		{
			return false;
		}
		(TermFactory terms, ImmutableArray<NativePath> paths) = original;
		NativeFunctionTrace trace = tracer.Trace(address, a => a == Original, (events, _) => IsPossible(paths, events), paths.Length, terms, (events, _) => FindCopy(paths, events) is not null);
		return paths.All(p => trace.Paths.Any(t => FindCopy(paths, t.Events.AsSpan()) == p));
	}

	/// <summary>
	/// Follows a function that begins with a copy, and shows a call of the original in its place.
	/// </summary>
	/// <param name="address">The address of the function.</param>
	/// <param name="isFunction">Whether a jump to an address counts as a call.</param>
	/// <param name="maximumPaths">The number of paths behind the copy above which the function is not of interest.</param>
	/// <returns>The trace, without any paths if a path does not begin with a copy.</returns>
	public NativeFunctionTrace Trace(ulong address, Func<ulong, bool> isFunction, int maximumPaths)
	{
		if (address == Original || TraceOriginal() is not { } original)
		{
			return new NativeFunctionTrace(new TermFactory(EngineLimits.Default), []);
		}
		(TermFactory terms, ImmutableArray<NativePath> paths) = original;
		NativeFunctionTrace trace = tracer.Trace(address, isFunction, (events, end) => end is not NativePathEnd.Unknown && IsPossible(paths, events), paths.Length * maximumPaths, terms);
		ImmutableArray<NativePath>.Builder shown = ImmutableArray.CreateBuilder<NativePath>(trace.Paths.Length);
		ImmutableArray<Term> arguments = [.. tracer.ArgumentRegisters.Select(r => terms.Runtime(new EntryRegister(r), 64))];
		NativeCall call = new(Original, null, arguments, terms.Runtime(new CallOutcome(0), 64));
		foreach (NativePath path in trace.Paths)
		{
			if (FindCopy(paths, path.Events.AsSpan()) is not { } copy)
			{
				return new NativeFunctionTrace(terms, []);
			}
			shown.Add(path with { Events = [call, .. path.Events.AsSpan(copy.Events.Length..)] });
		}
		return new NativeFunctionTrace(terms, shown.MoveToImmutable());
	}

	/// <summary>
	/// The paths of the original in terms that can be compared with those of a copy, or null if it does more than such a function can do.
	/// </summary>
	private NativeFunctionTrace? TraceOriginal()
	{
		NativeFunctionTrace trace = tracer.Trace(Original, _ => false, static (events, end) => end is not NativePathEnd.Unknown && events is [] or [NativeCondition, ..], 2);
		return trace.Paths is [{ End: NativePathEnd.Returns } first, { End: NativePathEnd.Returns } second]
			&& IsTestOfClass(first) && IsTestOfClass(second)
			&& first.Calls.Any() != second.Calls.Any()
				? trace
				: null;
	}

	/// <summary>
	/// Whether a path tests one thing of the class and only calls functions after that, one of them with the class.
	/// </summary>
	private bool IsTestOfClass(NativePath path)
	{
		return path.Events is [NativeCondition { Condition: { Kind: not TermKind.Undefined } condition }, .. ImmutableArray<NativeEvent> calls]
			&& !condition.Contains(TermContents.Undefined)
			&& calls.All(e => e is NativeCall { Target: not 0 })
			&& (calls.IsEmpty || path.Calls.Any(c => NativeFunctionTrace.IsEntry(c.Arguments[0], tracer.ArgumentRegisters[0])));
	}

	/// <summary>
	/// Whether some events are the start of a path that begins with a copy.
	/// </summary>
	private bool IsPossible(ImmutableArray<NativePath> paths, ReadOnlySpan<NativeEvent> events)
	{
		foreach (NativePath path in paths)
		{
			int length = int.Min(path.Events.Length, events.Length);
			if (IsSame(path.Events.AsSpan(0, length), events[..length]))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The path of the original with which some events begin, or null.
	/// </summary>
	private NativePath? FindCopy(ImmutableArray<NativePath> paths, ReadOnlySpan<NativeEvent> events)
	{
		foreach (NativePath path in paths)
		{
			if (path.Events.Length <= events.Length && IsSame(path.Events.AsSpan(), events[..path.Events.Length]))
			{
				return path;
			}
		}
		return null;
	}

	private bool IsSame(ReadOnlySpan<NativeEvent> original, ReadOnlySpan<NativeEvent> copy)
	{
		for (int i = 0; i < original.Length; i++)
		{
			bool isSame = (original[i], copy[i]) switch
			{
				(NativeCondition a, NativeCondition b) => a.Condition == b.Condition,
				(NativeCall a, NativeCall b) => a.Target == b.Target && a.Name == b.Name && IsSame(a.Arguments, b.Arguments),
				_ => false,
			};
			if (!isSame)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether two calls get the same arguments.
	/// </summary>
	/// <remarks>
	/// Nobody knows how many a function takes. A register that the original has not set is none of them, except for the first one. The lock is
	/// in the stack frame, and that is another place in each function.
	/// </remarks>
	private bool IsSame(ImmutableArray<Term> original, ImmutableArray<Term> copy)
	{
		for (int i = 0; i < original.Length; i++)
		{
			Term expected = original[i];
			bool isLocal = expected.Contains(TermContents.StackAddress | TermContents.Undefined);
			if (i > 0 && (NativeFunctionTrace.IsEntry(expected, tracer.ArgumentRegisters[i]) || expected.Contains(TermContents.Undefined)))
			{
				continue;
			}
			if (expected != copy[i] && !(isLocal && copy[i].Contains(TermContents.StackAddress | TermContents.Undefined)))
			{
				return false;
			}
		}
		return true;
	}
}
