using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the methods that can fail with a division although the compilers believe that they never throw.
/// </summary>
/// <remarks>
/// <para>
/// For a C++ compiler a division does not throw. If a method does nothing else that could, the compiler knows that calling it does
/// not throw either, and removes a <c>try</c> block around the call without a trace. In C# the exception would have been caught.
/// </para>
/// <para>
/// The answers only depend on the code, not on the order of the questions, and can be asked for by many threads.
/// </para>
/// </remarks>
internal sealed class SilentDivisions
{
	/// <summary>
	/// The number of functions that are looked at for one answer. Nearly all of them call something that throws, which ends the search.
	/// </summary>
	private const int MaximumFunctions = 64;

	private readonly IRuntimeHelpers helpers;
	private readonly IGameMethods methods;
	private readonly FunctionReader functions;
	private readonly ConcurrentDictionary<ulong, FunctionSummary?> summaries = new();
	private readonly ConcurrentDictionary<ulong, bool> answers = new();

	public SilentDivisions(INativeImage image, IUnwindTable unwindTable, IRuntimeHelpers helpers, IGameMethods methods, EngineLimits limits)
	{
		this.helpers = helpers;
		this.methods = methods;
		functions = new FunctionReader(image, unwindTable, limits);
	}

	/// <summary>
	/// Whether calling the managed method at an address may fail with a division that the compiler of the caller did not expect. It is
	/// also true if that is not known.
	/// </summary>
	public bool Contains(ulong address)
	{
		return answers.GetOrAdd(address, Find);
	}

	private bool Find(ulong address)
	{
		// All functions that can be reached, as long as nothing on the way certainly throws.
		SortedDictionary<ulong, FunctionSummary> reached = [];
		Stack<ulong> pending = new([address]);
		while (pending.TryPop(out ulong next))
		{
			if (reached.ContainsKey(next))
			{
				continue;
			}
			if (reached.Count >= MaximumFunctions || summaries.GetOrAdd(next, Summarize) is not { } summary)
			{
				return true;
			}
			reached.Add(next, summary);
			if (!summary.CanUnwind)
			{
				foreach (ulong callee in summary.Callees)
				{
					pending.Push(callee);
				}
			}
		}
		HashSet<ulong> throwing = [.. reached.Where(r => r.Value.CanUnwind).Select(r => r.Key)];
		Spread(reached, throwing, _ => true);
		HashSet<ulong> dividing = [.. reached.Where(r => r.Value.HasDivision && !throwing.Contains(r.Key)).Select(r => r.Key)];
		Spread(reached, dividing, f => !throwing.Contains(f));
		return dividing.Contains(address);
	}

	/// <summary>
	/// Adds the callers of the members of a set until nothing changes.
	/// </summary>
	private static void Spread(SortedDictionary<ulong, FunctionSummary> reached, HashSet<ulong> members, Func<ulong, bool> isPossible)
	{
		bool hasChanged = true;
		while (hasChanged)
		{
			hasChanged = false;
			foreach ((ulong function, FunctionSummary summary) in reached)
			{
				if (!members.Contains(function) && isPossible(function) && summary.Callees.Any(members.Contains))
				{
					members.Add(function);
					hasChanged = true;
				}
			}
		}
	}

	/// <summary>
	/// Looks at the code of one function, or returns null if it cannot be read.
	/// </summary>
	private FunctionSummary? Summarize(ulong address)
	{
		functions.Read(address, out MethodCode? code, out _);
		if (code is null)
		{
			return null;
		}
		List<NativeInstruction> instructions = Decode(code, out bool isComplete);
		if (!code.IsExact && !instructions.All(i => i.CanBeInLeaf))
		{
			return null;
		}
		HashSet<ulong> targets = [.. instructions.Where(i => i.HasTarget).Select(i => i.NearBranchTarget)];
		bool canUnwind = false;
		bool hasDivision = false;
		SortedSet<ulong> callees = [];
		for (int i = 0; i < instructions.Count; i++)
		{
			NativeInstruction instruction = instructions[i];
			hasDivision |= instruction.IsDivision && !X86ConstantDivisors.Contains(instructions, i, targets);
			canUnwind |= instruction.FlowControl is FlowControl.IndirectCall;
			if (instruction.HasTarget)
			{
				ulong target = instruction.NearBranchTarget;
				// A jump inside of the function leads to no helper, and finding that out for each of them takes long.
				canUnwind |= (target == address || !IsInside(code, target)) && helpers.Find(target) is { } helper && CanThrow(helper.Role);
				if (methods.HasOwner(target))
				{
					callees.Add(target);
				}
			}
		}
		// Once something throws, the rest does not matter.
		return isComplete || canUnwind ? new FunctionSummary(canUnwind, hasDivision, [.. callees]) : null;
	}

	/// <summary>
	/// Decodes a function from its start to its end, or as far as possible if there is something else in it, such as a jump table.
	/// </summary>
	private static List<NativeInstruction> Decode(MethodCode code, out bool isComplete)
	{
		isComplete = true;
		List<NativeInstruction> instructions = [];
		for (int i = 0; i < code.Ranges.Length; i++)
		{
			InstructionReader reader = InstructionReader.Create(code.Processor, code.Bytes[i], code.Ranges[i].Start);
			ulong address = code.Ranges[i].Start;
			ulong lastTarget = 0;
			while (address < code.Ranges[i].End)
			{
				if (reader.Read(address) is not { } instruction)
				{
					isComplete = false;
					break;
				}
				address = instruction.NextIP;
				instructions.Add(instruction);
				if (instruction.FlowControl is FlowControl.ConditionalBranch or FlowControl.UnconditionalBranch && instruction.HasTarget)
				{
					lastTarget = ulong.Max(lastTarget, code.Ranges[i].Contains(instruction.NearBranchTarget) ? instruction.NearBranchTarget : 0);
				}
				// If the end is not known, it is where nothing goes on and no jump leads behind.
				bool isEnd = instruction.FlowControl is FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.IndirectBranch && lastTarget < instruction.NextIP;
				if (isEnd && !code.IsExact)
				{
					break;
				}
			}
		}
		return instructions;
	}

	/// <summary>
	/// Whether a helper really throws exceptions, so that no compiler can believe otherwise.
	/// </summary>
	private static bool IsInside(MethodCode code, ulong address)
	{
		foreach (CodeRange range in code.Ranges)
		{
			if (range.Contains(address))
			{
				return code.IsExact;
			}
		}
		return false;
	}

	private static bool CanThrow(HelperRole role)
	{
		return ThrowBlocks.IsThrow(role) || role is HelperRole.InitializeClass or HelperRole.AllocateObject or HelperRole.AllocateArray
			or HelperRole.Box or HelperRole.Unbox or HelperRole.CastClass or HelperRole.FindInterfaceMethod;
	}
}
