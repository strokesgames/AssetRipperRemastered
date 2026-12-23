using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the functions that are only pieces of methods.
/// </summary>
/// <remarks>
/// The headers of IL2CPP are full of small inline functions: the store of an object in an array, for example, checks the index, stores the
/// reference and marks it for the garbage collector. A compiler can leave such a function on its own. It has no name in the metadata and
/// is no helper with a role. <see cref="OutlinedCode"/> executes it at each call with what the caller passes.
/// </remarks>
internal sealed class Outlines
{
	private const int MaximumInstructions = 64;

	private readonly LifterServices services;
	private readonly FunctionReader functions;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ulong, ControlFlowGraph?> graphs = new();

	/// <summary>
	/// Prepares a game.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="unwindTable">Where the functions of the binary start and end.</param>
	/// <param name="limits">The limits for a method, of which a function like this uses only a small part.</param>
	public Outlines(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.services = services;
		this.limits = limits with { Instructions = MaximumInstructions };
		functions = new FunctionReader(services.Image, unwindTable, limits);
	}

	/// <summary>
	/// The code of a function that could be one of them, or null.
	/// </summary>
	/// <param name="address">The address of a function that is no managed method and has no role.</param>
	public ControlFlowGraph? Find(ulong address)
	{
		return graphs.GetOrAdd(address, Read);
	}

	private ControlFlowGraph? Read(ulong address)
	{
		if (functions.Read(address, out MethodCode? code, out bool hasHandler) is not null || hasHandler)
		{
			return null;
		}
		try
		{
			ControlFlowGraph graph = new(code!, limits, services.IsFunction, services.NeverReturns);
			// A function that only returns is none of these. Its call could mean anything that a build has left out.
			return graph.Blocks.Sum(b => b.Instructions.Length) > 1 && graph.Blocks.All(b => b.Instructions.All(IsPossible)) ? graph : null;
		}
		catch (StubException)
		{
			// The function is too large or not understood, which only means that it is something else.
			return null;
		}
	}

	/// <summary>
	/// Whether an instruction can be in such a function: it calls nothing except for helpers that throw.
	/// </summary>
	private bool IsPossible(Instruction instruction)
	{
		return instruction.FlowControl switch
		{
			FlowControl.Call => instruction.Op0Kind is OpKind.NearBranch64 && services.NeverReturns(instruction.NearBranchTarget),
			FlowControl.IndirectCall or FlowControl.IndirectBranch => false,
			_ => true,
		};
	}
}
