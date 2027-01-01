namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the functions inside the runtime that its exported functions pass their arguments on to.
/// </summary>
/// <remarks>
/// <para>
/// The exported functions are the documented interface between the engine and the runtime, so their meaning is known. Generated code
/// does not call them. It calls small functions of its own that lead to the same places, and those places are what this class finds:
/// it follows an exported function as long as all it does is to hand over what it got.
/// </para>
/// <para>
/// Immutable and safe to share between threads.
/// </para>
/// </remarks>
internal sealed class RuntimeFunctions
{
	/// <summary>
	/// The name of the function that stores a reference at an address and tells the garbage collector.
	/// </summary>
	public const string StoreExport = "il2cpp_gc_wbarrier_set_field";

	private const int MaximumHops = 8;

	private static readonly (RuntimeFunction Function, string Export, int ArgumentCount)[] Exports =
	[
		(RuntimeFunction.NewObject, "il2cpp_object_new", 1),
		(RuntimeFunction.NewArray, "il2cpp_array_new_specific", 2),
		(RuntimeFunction.BoxValue, "il2cpp_value_box", 2),
		(RuntimeFunction.InitializeClass, "il2cpp_runtime_class_init", 1),
		(RuntimeFunction.IsAssignableFrom, "il2cpp_class_is_assignable_from", 2),
		(RuntimeFunction.UnboxObject, "il2cpp_object_unbox", 1),
		(RuntimeFunction.RaiseException, "il2cpp_raise_exception", 1),
		(RuntimeFunction.ResolveInternalCall, "il2cpp_resolve_icall", 1),
		(RuntimeFunction.GetTypeObject, "il2cpp_type_get_object", 1),
		(RuntimeFunction.GetClass, "il2cpp_class_from_type", 1),
	];

	private readonly Dictionary<ulong, RuntimeFunction> functions = [];
	private readonly CodeRunReader code;
	private readonly NativeTracer tracer;

	/// <summary>
	/// Recognizes copies of the function that prepares a class, or null if nobody knows that function.
	/// </summary>
	public ClassPreparationCopies? ClassPreparation { get; }

	/// <param name="code">The code of the image.</param>
	/// <param name="symbols">The exported functions.</param>
	/// <param name="tracer">Shows what a function does.</param>
	/// <param name="isManaged">Whether an address belongs to a managed method, which is never a function of the runtime.</param>
	public RuntimeFunctions(CodeRunReader code, IImageSymbols symbols, NativeTracer tracer, Func<ulong, bool> isManaged)
	{
		this.code = code;
		this.tracer = tracer;
		HashSet<ulong> ambiguous = [];
		foreach ((RuntimeFunction function, string export, int argumentCount) in Exports)
		{
			AddChain(symbols.FindExport(export), function, argumentCount);
		}
		AddChain(FindWriteBarrier(symbols.FindExport(StoreExport)), RuntimeFunction.WriteBarrier, 1);
		ulong? preparation = FindClassPreparation();
		AddChain(preparation, RuntimeFunction.PrepareClass, 1);
		// The linker can fold two functions that do the same, and then neither name is right for the other's callers.
		foreach (ulong address in ambiguous)
		{
			functions.Remove(address);
		}
		ClassPreparation = preparation is { } original && Contains(original) ? new ClassPreparationCopies(tracer, original) : null;

		void AddChain(ulong? address, RuntimeFunction function, int argumentCount)
		{
			for (int i = 0; i < MaximumHops && address is { } current && !isManaged(current); i++)
			{
				if (!functions.TryAdd(current, function) && functions[current] != function)
				{
					ambiguous.Add(current);
				}
				address = FindReceiver(current, argumentCount);
			}
		}
	}

	/// <summary>
	/// Whether an address is one of the functions.
	/// </summary>
	public bool Contains(ulong address)
	{
		return functions.ContainsKey(address);
	}

	/// <summary>
	/// The function at an address, or null.
	/// </summary>
	public RuntimeFunction? Find(ulong address)
	{
		return functions.TryGetValue(address, out RuntimeFunction function) ? function : null;
	}

	/// <summary>
	/// The function that comes first when an object or an array is created, or null if there is no such function.
	/// </summary>
	/// <remarks>
	/// Both need the size of an object, which a class has only after it is prepared. The native compiler can have put a copy of the function
	/// into one of them.
	/// </remarks>
	private ulong? FindClassPreparation()
	{
		ulong[] creations = [.. functions.Where(p => p.Value is RuntimeFunction.NewObject or RuntimeFunction.NewArray)
			.Where(p => FindReceiver(p.Key, p.Value is RuntimeFunction.NewArray ? 2 : 1) is null)
			.Select(p => p.Key)];
		if (creations is not [ulong one, ulong other])
		{
			return null;
		}
		return (FindFirst(one), FindFirst(other)) switch
		{
			({ } a, { } b) => a == b ? a : null,
			({ } a, null) => new ClassPreparationCopies(tracer, a).IsAtStart(other) ? a : null,
			(null, { } b) => new ClassPreparationCopies(tracer, b).IsAtStart(one) ? b : null,
			_ => null,
		};

		ulong? FindFirst(ulong address)
		{
			return tracer.FindFirstCall(address) is { Target: not 0 } call && NativeFunctionTrace.IsEntry(call.Arguments[0], tracer.ArgumentRegisters[0]) ? call.Target : null;
		}
	}

	/// <summary>
	/// The function to which another one passes on its arguments and whose result it returns, or null if it does more than that.
	/// </summary>
	private ulong? FindReceiver(ulong address, int argumentCount)
	{
		CodeRun run = code.Read(address);
		if (run.End is not (CodeRunEnd.Jump or CodeRunEnd.Call))
		{
			return null;
		}
		ulong receiver = run.Last.NearBranchTarget;
		NativeFunctionTrace trace = tracer.Trace(address, a => a == receiver);
		if (trace.Paths is not [{ Events: [NativeCall call] } path] || call.Target != receiver || path.End is NativePathEnd.Unknown)
		{
			return null;
		}
		for (int i = 0; i < argumentCount; i++)
		{
			if (!NativeFunctionTrace.IsEntry(call.Arguments[i], tracer.ArgumentRegisters[i]))
			{
				return null;
			}
		}
		return NativeFunctionTrace.IsWithoutResult(path) ? receiver : null;
	}

	/// <summary>
	/// The function that is called after storing the third argument at the address in the second one, or null.
	/// </summary>
	private ulong? FindWriteBarrier(ulong? export)
	{
		// The exported function either does it itself or passes both on to one that does.
		int address = 1;
		int value = 2;
		ulong? current = export;
		for (int i = 0; i < 2 && current is { } start; i++)
		{
			CodeRun run = code.Read(start);
			if (run.End is not (CodeRunEnd.Jump or CodeRunEnd.Call))
			{
				return null;
			}
			ulong receiver = run.Last.NearBranchTarget;
			if (tracer.Trace(start, a => a == receiver).Paths is not [{ End: not NativePathEnd.Unknown } path] || path.Calls.ToArray() is not [NativeCall call])
			{
				return null;
			}
			bool passesAddress = NativeFunctionTrace.IsEntry(call.Arguments[0], tracer.ArgumentRegisters[address]);
			if (passesAddress && path.Events is [NativeStore { Size: 8 } store, NativeCall]
				&& NativeFunctionTrace.IsEntry(store.Address, tracer.ArgumentRegisters[address])
				&& NativeFunctionTrace.IsEntry(store.Value, tracer.ArgumentRegisters[value]))
			{
				return receiver;
			}
			bool passesValue = NativeFunctionTrace.IsEntry(call.Arguments[1], tracer.ArgumentRegisters[value]);
			current = passesAddress && passesValue && path.Events.Length == 1 ? receiver : null;
			address = 0;
			value = 1;
		}
		return null;
	}
}
