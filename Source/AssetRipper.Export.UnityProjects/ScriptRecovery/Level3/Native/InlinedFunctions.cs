using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the functions without a name whose code can take the place of their calls.
/// </summary>
/// <remarks>
/// <para>
/// If the linker optimizes the whole binary, it makes copies of methods for arguments that are always the same, for example of
/// <c>UnityEngine.Object.op_Inequality</c> for a comparison with null. No table of the game knows them. C++ templates of the generated
/// code are such functions, too.
/// </para>
/// <para>
/// Nothing has to be known about such a function. The method does what the function does, so its code is followed as if the native
/// compiler had put it there, and whatever is not understood in it keeps the method a stub.
/// </para>
/// </remarks>
internal sealed class InlinedFunctions
{
	private const int MaximumInstructions = 400;

	private readonly LifterServices services;
	private readonly FunctionReader functions;
	private readonly EngineLimits limits;
	private readonly ConcurrentDictionary<ulong, ControlFlowGraph?> graphs = new();

	/// <summary>
	/// Prepares a game.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="unwindTable">Where the functions of the binary start and end.</param>
	/// <param name="limits">The limits for a method, of which a function can only use a part.</param>
	public InlinedFunctions(LifterServices services, IUnwindTable unwindTable, EngineLimits limits)
	{
		this.services = services;
		this.limits = limits with { Instructions = MaximumInstructions };
		functions = new FunctionReader(services.Image, unwindTable, limits);
	}

	/// <summary>
	/// The code of a function, or null if it has a name, a handler, or anything that a copy could not have.
	/// </summary>
	public ControlFlowGraph? Find(ulong address)
	{
		return graphs.GetOrAdd(address, Read);
	}

	private ControlFlowGraph? Read(ulong address)
	{
		if (services.IsFunction(address) || functions.Read(address, out MethodCode? code, out bool hasHandler) is not null || hasHandler)
		{
			return null;
		}
		try
		{
			ControlFlowGraph graph = new(code!, limits, services.IsFunction, services.NeverReturns);
			// A function that only returns is what is left of something that the build has removed, and nobody knows what that was.
			bool isEmpty = graph.Blocks.First().Instructions[0].FlowControl is FlowControl.Return;
			return !isEmpty && InlinedCode.CanCopy(graph) ? graph : null;
		}
		catch (StubException)
		{
			// The function is too large or not understood.
			return null;
		}
	}
}
