using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the C++ function that throws, and the functions of the runtime that throw an exception object as it is.
/// </summary>
/// <remarks>
/// <para>
/// Linux and Android find the C++ functions by name. On Windows they are a part of the binary and have none. There the way goes from
/// <c>il2cpp_raise_exception</c>, which must end with the function in question and must give it the description of the wrapper.
/// </para>
/// <para>
/// Throwing an object for the first time removes what is left in it from the last time. Passing it on does not, so a function that does
/// anything but put the object into a wrapper does not pass it on. The two are <c>throw e;</c> and <c>throw;</c> in C#.
/// </para>
/// </remarks>
internal sealed class NativeThrows
{
	private const string RaiseExport = "il2cpp_raise_exception";
	private const string ThrowName = "__cxa_throw";
	private const string AllocateName = "__cxa_allocate_exception";
	private const int MaximumDepth = 4;
	private const int MaximumFunctions = 64;

	private readonly ConcurrentDictionary<ulong, bool> passing = new();
	private readonly NativeTracer tracer;
	private readonly NoReturnAnalysis returns;
	private readonly ExceptionWrappers wrappers;
	private readonly CodeRunReader code;
	private readonly IImageSymbols symbols;
	private readonly Lazy<ulong?> throwFunction;

	/// <param name="code">The code of the image.</param>
	/// <param name="symbols">The names of imported and exported functions.</param>
	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="returns">Tells which functions do not return.</param>
	/// <param name="wrappers">Recognizes what is thrown.</param>
	/// <param name="isManaged">Whether an address belongs to a managed method.</param>
	public NativeThrows(CodeRunReader code, IImageSymbols symbols, NativeTracer tracer, NoReturnAnalysis returns, ExceptionWrappers wrappers, Func<ulong, bool> isManaged)
	{
		this.code = code;
		this.symbols = symbols;
		this.tracer = tracer;
		this.returns = returns;
		this.wrappers = wrappers;
		throwFunction = new Lazy<ulong?>(() => symbols.FindExport(RaiseExport) is { } start ? FindThrowFunction(start, isManaged) : null);
	}

	/// <summary>
	/// Whether the function at an address is the one of C++ that throws. It never returns, whatever its code looks like.
	/// </summary>
	public bool IsThrow(ulong address)
	{
		return FindImport(address) is { } name ? name == ThrowName : throwFunction.Value == address;
	}

	/// <summary>
	/// Whether a function throws the exception object in its first argument and does nothing else with it.
	/// </summary>
	public bool PassesOn(ulong address)
	{
		return passing.TryGetValue(address, out bool result) ? result : passing.GetOrAdd(address, PassesOn(address, MaximumDepth));
	}

	private bool PassesOn(ulong address, int depth)
	{
		if (depth == 0 || FindImport(address) is not null || !returns.NeverReturns(address))
		{
			return false;
		}
		NativeFunctionTrace trace = tracer.Trace(address, IsThrow, null, 2);
		if (trace.Paths is not [{ End: NativePathEnd.NeverReturns } path])
		{
			return false;
		}
		return path.Events switch
		{
			[NativeCall { Target: not 0 } call] when IsThrow(call.Target) => IsEntry(call.Pointee) && IsWrapper(call),
			[NativeCall { Target: not 0 } call] => IsEntry(call.Arguments[0]) && PassesOn(call.Target, depth - 1),
			[NativeCall { Target: not 0 } constructor, NativeCall { Target: not 0 } call] => constructor.Pointee is not null && IsEntry(constructor.Arguments[1]) && IsConstructor(constructor.Target)
				&& IsThrow(call.Target) && call.Arguments[0] == constructor.Arguments[0] && IsWrapper(call),
			[NativeCall { Target: not 0 } allocation, NativeStore { Size: 8 } store, NativeCall { Target: not 0 } call] => FindImport(allocation.Target) == AllocateName
				&& store.Address == allocation.Result && IsEntry(store.Value)
				&& IsThrow(call.Target) && call.Arguments[0] == allocation.Result && IsWrapper(call),
			_ => false,
		};
	}

	/// <summary>
	/// The name of the function of another library to which an address jumps, or null if the address is not such a jump.
	/// </summary>
	private string? FindImport(ulong address)
	{
		return code.Read(address) is { IsImportStub: true } jump ? symbols.FindImport(jump.Pointer) ?? "" : null;
	}

	/// <summary>
	/// Whether all that a function does is to store its second argument at the address in the first one, as the constructor of the
	/// wrapper does.
	/// </summary>
	private bool IsConstructor(ulong address)
	{
		return tracer.Trace(address, _ => false, null, 2).Paths is [{ End: NativePathEnd.Returns, Events: [NativeStore { Size: 8 } store] }]
			&& IsEntry(store.Address) && NativeFunctionTrace.IsEntry(store.Value, tracer.ArgumentRegisters[1]);
	}

	private bool IsEntry(Term? value)
	{
		return value is not null && NativeFunctionTrace.IsEntry(value, tracer.ArgumentRegisters[0]);
	}

	private bool IsWrapper(NativeCall call)
	{
		return call.Arguments[1] is { IsConstant: true, IsZero: false } description && wrappers.IsThrownWrapper((ulong)description.Value);
	}

	/// <summary>
	/// Follows the function that throws an object to the function that gets the wrapper, or returns null if there is not exactly one.
	/// </summary>
	private ulong? FindThrowFunction(ulong start, Func<ulong, bool> isManaged)
	{
		HashSet<ulong> visited = [start];
		HashSet<ulong> found = [];
		Queue<(ulong Address, int Depth)> pending = new([(start, MaximumDepth)]);
		while (pending.TryDequeue(out (ulong Address, int Depth) current) && visited.Count < MaximumFunctions)
		{
			foreach (NativeCall call in tracer.Trace(current.Address, _ => false).Paths.SelectMany(p => p.Calls))
			{
				if (call.Target == 0 || call.Name is not null || isManaged(call.Target))
				{
					continue;
				}
				if (IsWrapper(call))
				{
					found.Add(call.Target);
				}
				else if (current.Depth > 1 && visited.Add(call.Target))
				{
					pending.Enqueue((call.Target, current.Depth - 1));
				}
			}
		}
		return found is { Count: 1 } ? found.First() : null;
	}
}
