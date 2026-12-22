using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the functions that only look for a method in the virtual table of an object and call it.
/// </summary>
/// <remarks>
/// IL2CPP has a template for such calls. Clang puts it into every caller, MSVC often leaves it a function of its own, which is no
/// managed method and no helper of the runtime. This class only says which functions are worth a closer look. What one of them does is
/// found out at each call by executing it with what the caller passes.
/// </remarks>
internal sealed class Invokers
{
	private const int MaximumInstructions = 160;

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
	public Invokers(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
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
			return graph.Blocks.Any(b => b.Instructions.Any(i => i.FlowControl is FlowControl.IndirectCall or FlowControl.IndirectBranch)) ? graph : null;
		}
		catch (StubException)
		{
			// The function is too large or not understood, which only means that it is something else.
			return null;
		}
	}
}
