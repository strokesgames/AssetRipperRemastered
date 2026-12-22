using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Proves that a native function never returns to its caller.
/// </summary>
/// <remarks>
/// <para>
/// The proof follows all paths from the entry. Each has to end in a trap, in a C function that is documented not to return, or in a
/// call of a function for which the same holds. The compiler leaves a trap or nothing at all behind such a call, so what looks like
/// the next instruction may belong to another function; that only makes the proof fail. The code that runs when the exception passes
/// through one of the functions is a path too, because a function may catch what it throws.
/// </para>
/// <para>
/// The answer for a function depends on nothing but its code: calls are followed to a fixed depth, and a function at that depth is
/// taken to return. The order of the questions does not matter.
/// </para>
/// </remarks>
internal sealed class NoReturnAnalysis
{
	private const int MaximumCallDepth = 8;
	private const int MaximumRuns = 500;

	/// <summary>
	/// C and C++ functions that the platform's documentation says never return.
	/// </summary>
	private static readonly FrozenSet<string> ImportedFunctions = FrozenSet.Create(StringComparer.Ordinal,
		"__cxa_throw", "__cxa_rethrow", "__cxa_bad_cast", "__cxa_pure_virtual", "_Unwind_Resume", "_ZSt9terminatev",
		"abort", "exit", "_exit", "_Exit", "__stack_chk_fail", "__assert2", "pthread_exit", "longjmp", "siglongjmp",
		"_CxxThrowException", "ExitProcess", "FatalExit", "RaiseFailFastException", "terminate", "?terminate@@YAXXZ");

	private readonly ConcurrentDictionary<(ulong Address, int Depth), bool> answers = new();
	private readonly CodeRunReader code;
	private readonly IImageSymbols symbols;
	private readonly ICatchTable catches;
	private readonly Func<ulong, bool> isManaged;

	/// <param name="code">The code of the image.</param>
	/// <param name="symbols">The names of imported functions.</param>
	/// <param name="catches">What happens to exceptions.</param>
	/// <param name="isManaged">Whether an address belongs to a managed method. Such a method is always taken to return.</param>
	public NoReturnAnalysis(CodeRunReader code, IImageSymbols symbols, ICatchTable catches, Func<ulong, bool> isManaged)
	{
		this.code = code;
		this.symbols = symbols;
		this.catches = catches;
		this.isManaged = isManaged;
	}

	/// <summary>
	/// Whether the function at an address certainly does not return. False also means that it is not known.
	/// </summary>
	public bool NeverReturns(ulong address)
	{
		return NeverReturns(address, MaximumCallDepth);
	}

	/// <summary>
	/// Whether an imported function certainly does not return.
	/// </summary>
	/// <param name="pointer">The address of the pointer through which it is called.</param>
	public bool NeverReturnsThroughPointer(ulong pointer)
	{
		return symbols.FindImport(pointer) is { } name && ImportedFunctions.Contains(name);
	}

	private bool NeverReturns(ulong address, int depth)
	{
		if (depth == 0 || isManaged(address))
		{
			return false;
		}
		if (!answers.TryGetValue((address, depth), out bool answer))
		{
			answer = FollowPaths(address, depth);
			answers.TryAdd((address, depth), answer);
		}
		return answer;
	}

	private bool FollowPaths(ulong address, int depth)
	{
		// Calls wait until everything that can be reached without them is known, because most functions return on some short path.
		Stack<ulong> pending = new([address]);
		Stack<CodeRun> calls = [];
		HashSet<ulong> seen = [];
		HashSet<ulong> functions = [];
		while (pending.Count > 0 || calls.Count > 0)
		{
			if (pending.TryPop(out ulong start))
			{
				if (!seen.Add(start))
				{
					continue;
				}
				if (seen.Count > MaximumRuns || (start != address && isManaged(start))
					|| !catches.TryGetHandlers(start, out ulong function, out ImmutableArray<ulong> handlers))
				{
					return false;
				}
				if (functions.Add(function))
				{
					foreach (ulong handler in handlers)
					{
						pending.Push(handler);
					}
				}
				CodeRun run = code.Read(start);
				switch (run.End)
				{
					case CodeRunEnd.Continues or CodeRunEnd.ComputedCall:
						pending.Push(run.Next);
						break;
					case CodeRunEnd.Jump:
						pending.Push(run.Last.NearBranchTarget);
						break;
					case CodeRunEnd.ConditionalJump:
						pending.Push(run.Last.NearBranchTarget);
						pending.Push(run.Next);
						break;
					case CodeRunEnd.Call:
						calls.Push(run);
						break;
					case CodeRunEnd.CallThroughPointer:
						if (!NeverReturnsThroughPointer(run.Last.IPRelativeMemoryAddress))
						{
							pending.Push(run.Next);
						}
						break;
					case CodeRunEnd.JumpThroughPointer when NeverReturnsThroughPointer(run.Last.IPRelativeMemoryAddress):
					case CodeRunEnd.Trap:
						break;
					default:
						return false;
				}
			}
			else
			{
				CodeRun run = calls.Pop();
				if (!NeverReturns(run.Last.NearBranchTarget, depth - 1))
				{
					pending.Push(run.Next);
				}
			}
		}
		return true;
	}
}
