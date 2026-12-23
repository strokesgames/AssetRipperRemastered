using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Code that asks the runtime for a function of a native library the first time it runs.
/// </summary>
/// <remarks>
/// <para>
/// This is what IL2CPP makes of a method with <c>[DllImport]</c>: the lookup, and then a call through the pointer. The native compiler
/// can put it into the callers of that method. The metadata does not say the name of the function, but the code of the method itself is
/// known, and what is in a caller has to be the same lookup: with the same variable, the same function of the runtime and the same
/// request.
/// </para>
/// <para>
/// The runtime throws if it does not find the library or the function. That is a part of the method that is called, too.
/// </para>
/// </remarks>
internal sealed class LibraryFunctionLookup : CachedFunctionLookup
{
	private readonly LibraryCalls calls;

	/// <summary>
	/// The offsets and sizes of the parts of a request: address and length of the name of the library, the same for the function, the
	/// calling convention, the character set, the size of the parameters, and whether the name is exact.
	/// </summary>
	public static ImmutableArray<(int Offset, int Size)> RequestParts { get; } = [(0, 8), (8, 8), (16, 8), (24, 8), (32, 4), (36, 4), (40, 4), (44, 1)];

	protected override string Name => "lookup of a library function";

	/// <summary>
	/// Creates a lookup.
	/// </summary>
	/// <param name="context">The method.</param>
	/// <param name="graph">The code in which the lookup is.</param>
	/// <param name="memory">The memory of the method.</param>
	/// <param name="variable">The address of the variable.</param>
	/// <param name="cached">What the method has read from the variable.</param>
	public LibraryFunctionLookup(LiftingContext context, ControlFlowGraph graph, ManagedMemory memory, ulong variable, Term cached)
		: base(context.Services, context.Terms, graph, memory, variable, cached)
	{
		calls = context.LibraryCalls;
	}

	protected override bool TryExecute(NativeState state, NativeInstruction instruction)
	{
		if (instruction.FlowControl is not FlowControl.Call || !instruction.HasTarget || Function is not null
			|| ReadRequest(state) is not { } request
			|| calls.Find(Variable, instruction.NearBranchTarget, request) is not { } method)
		{
			return false;
		}
		Function = Terms.Runtime(new RuntimeValue(RuntimeValueKind.LibraryFunction, method), 64);
		Services.Clobber(Terms, state, 0);
		state.Write(state.Registers.Result, Function);
		return true;
	}

	/// <summary>
	/// The request that the first argument leads to, or null if a part of it is not constant.
	/// </summary>
	private ImmutableArray<ulong>? ReadRequest(NativeState state)
	{
		if (NativeState.GetStackOffset(Services.GetHelperArgument(state, 0)) is not { } start)
		{
			return null;
		}
		ImmutableArray<ulong>.Builder result = ImmutableArray.CreateBuilder<ulong>(RequestParts.Length);
		foreach ((int offset, int size) in RequestParts)
		{
			Term value = state.Frame.Load(Terms, start + offset, size);
			if (RuntimeValue.GetImageAddress(value) is { } address)
			{
				result.Add(address);
			}
			else if (value.IsConstant)
			{
				result.Add((ulong)value.Value);
			}
			else
			{
				return null;
			}
		}
		return result.MoveToImmutable();
	}
}
