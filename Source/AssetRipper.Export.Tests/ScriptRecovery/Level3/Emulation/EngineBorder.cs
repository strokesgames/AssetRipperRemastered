using LibCpp2IL.Metadata;
using System.IO.Hashing;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Everything that the code calls and the witness does not run: the engine, delegates that nobody has written, and methods of the class
/// library that need a real computer. Each call is written down and gets a random answer, which only depends on the run and on the number of the call.
/// </summary>
internal sealed class EngineBorder
{
	/// <summary>
	/// What a call that fails can throw.
	/// </summary>
	private static readonly string[] Failing = ["InvalidOperationException", "Exception", "ArgumentException", "FormatException", "NotSupportedException", "InvalidCastException"];

	private const ulong EngineStart = 0x1700000000;
	private const int EngineObjectSize = 64;
	private const int NumberOffset = 8;

	private readonly EmulatedMachine machine;
	private readonly RuntimeStructures structures;
	private readonly Dictionary<string, ulong> functions = new(StringComparer.Ordinal);
	private readonly Dictionary<ulong, int> delegates = [];
	private readonly Dictionary<ulong, WitnessMethod> recorded = [];
	private readonly List<LoggedCall> calls = [];
	private readonly ulong delegateCode;

	/// <summary>
	/// The number of objects that the engine has.
	/// </summary>
	public const int EngineObjectCount = 1024;

	/// <summary>
	/// The calls of the current run.
	/// </summary>
	public IReadOnlyList<LoggedCall> Calls => calls;

	/// <summary>
	/// The number of the call for which to keep the memory, or -1.
	/// </summary>
	public int SnapshotCall { get; set; } = -1;

	/// <summary>
	/// The memory at the time of <see cref="SnapshotCall"/>.
	/// </summary>
	public MemorySnapshot? Snapshot { get; private set; }

	/// <summary>
	/// The constants of the method, for the answers.
	/// </summary>
	public WitnessHints Hints { get; set; } = new();

	/// <summary>
	/// Whether hardly any answer is null.
	/// </summary>
	public bool IsFull { get; set; }

	/// <summary>
	/// Decides about the answers.
	/// </summary>
	public int Seed { get; set; }

	/// <summary>
	/// Whether some calls end with an exception in place of an answer, so that the handlers of a method run too.
	/// </summary>
	public bool IsFailing { get; set; }

	/// <summary>
	/// How many calls have failed because of <see cref="IsFailing"/>.
	/// </summary>
	public int Failures { get; private set; }

	/// <param name="machine">The machine.</param>
	/// <param name="structures">The structures of the runtime.</param>
	public EngineBorder(EmulatedMachine machine, RuntimeStructures structures)
	{
		this.machine = machine;
		this.structures = structures;
		byte[] objects = new byte[EngineObjectSize * EngineObjectCount];
		for (int i = 0; i < EngineObjectCount; i++)
		{
			BitConverter.TryWriteBytes(objects.AsSpan(i * EngineObjectSize + NumberOffset), 100 + i);
		}
		machine.Memory.Add("engine", EngineStart, objects);
		delegateCode = machine.AddFunction(new NativeFunction("a delegate of nobody", _ => RunDelegate(false)));
	}

	/// <summary>
	/// Starts a new run.
	/// </summary>
	public void Reset()
	{
		delegates.Clear();
		calls.Clear();
		Snapshot = null;
	}

	/// <summary>
	/// The address of an object of the engine. Its number is in it, where the code of the engine reads it.
	/// </summary>
	public ulong GetEngineObject(int number)
	{
		return EngineStart + (ulong)(number * EngineObjectSize);
	}

	/// <summary>
	/// The number of a delegate that nobody has written, or null.
	/// </summary>
	public int? FindDelegate(ulong address)
	{
		return delegates.TryGetValue(address, out int number) ? number : null;
	}

	/// <summary>
	/// The numbers of all delegates that nobody has written.
	/// </summary>
	public Dictionary<ulong, int> CopyDelegates()
	{
		return new Dictionary<ulong, int>(delegates);
	}

	/// <summary>
	/// Makes a delegate that writes down its calls and answers with a random value.
	/// </summary>
	public ulong CreateDelegate(WitnessType type)
	{
		ulong address = structures.NewObject(type);
		machine.Memory.WriteNumber(address + (uint)type.FindField("method_ptr").Offset, sizeof(ulong), delegateCode);
		machine.Memory.WriteNumber(address + (uint)type.FindField("invoke_impl").Offset, sizeof(ulong), delegateCode);
		machine.Memory.WriteNumber(address + (uint)type.FindField("method_code").Offset, sizeof(ulong), address);
		delegates.Add(address, delegates.Count);
		return address;
	}

	/// <summary>
	/// Answers the call of a delegate if nobody has written it.
	/// </summary>
	/// <param name="hasCode">Whether other delegates have code that can run now.</param>
	public FunctionEnd RunDelegate(bool hasCode)
	{
		// The object comes behind the place for a large result, which is not in an object.
		ulong first = machine.GetArgument(0);
		ulong address = RuntimeStructures.IsInHeap(first) || RuntimeStructures.IsInLibrary(first) ? first : machine.GetArgument(1);
		if (FindDelegate(address) is not { } number)
		{
			return hasCode ? FunctionEnd.RunCode : throw new NotPossibleException("code that belongs to a delegate of nobody");
		}
		WitnessType type = structures.GetObjectType(machine.Memory, address);
		WitnessMethod invoke = type.Definition!.Methods!.First(m => m.Name == "Invoke") is { } definition ? structures.Types.Get(definition, type, []) : throw new NotPossibleException("a delegate without a method", type.Name);
		Record($"delegate {number}", invoke);
		return FunctionEnd.Return;
	}

	/// <summary>
	/// The address of a function of the engine.
	/// </summary>
	/// <param name="name">Its name with the type, and maybe with the parameters.</param>
	public ulong GetFunction(string name)
	{
		if (!functions.TryGetValue(name, out ulong address))
		{
			WitnessMethod method = FindEngineMethod(name) ?? throw new NotPossibleException($"engine function {name}");
			address = machine.AddFunction(new NativeFunction(name, m =>
			{
				RunEngine(method);
				return FunctionEnd.Return;
			}));
			functions.Add(name, address);
		}
		return address;
	}

	/// <summary>
	/// Writes down a call of a method and answers it.
	/// </summary>
	public void Record(string name, WitnessMethod method)
	{
		WitnessType[] types = CallingConvention.GetArgumentTypes(method, structures.Types);
		byte[][] arguments = CallingConvention.ReadArguments(machine, method, types);
		byte[][] logged = new byte[types.Length][];
		WitnessType[] loggedTypes = new WitnessType[types.Length];
		for (int i = 0; i < types.Length; i++)
		{
			bool isPlace = types[i].IsPlace && BitConverter.ToUInt64(arguments[i]) != 0 && !IsWrittenOnly(method, i);
			loggedTypes[i] = isPlace ? types[i].Element! : types[i];
			logged[i] = isPlace ? machine.Memory.ReadBytes(BitConverter.ToUInt64(arguments[i]), loggedTypes[i].Size) : types[i].IsPlace ? [] : arguments[i];
		}
		int number = calls.Count;
		KeepSnapshot(number);
		calls.Add(new LoggedCall(name, logged, loggedTypes, GetState()));
		WitnessWorld world = new(structures, machine.Memory, this, Hints, unchecked(Seed * 7919 + number + 1), IsFull);
		for (int i = 0; i < types.Length; i++)
		{
			if (IsWrittenOnly(method, i))
			{
				machine.Memory.Write(BitConverter.ToUInt64(arguments[i]), world.CreateBytes(types[i].Element!, 2));
			}
		}
		if (IsFailing && !structures.IsPreparing && FindFailure(Seed, number) is { } exception)
		{
			Failures++;
			throw new ManagedException(structures.NewException(exception));
		}
		CallingConvention.WriteResult(machine, method, method.Result.IsVoid ? [] : world.CreateBytes(method.Result, 1));
	}

	/// <summary>
	/// The exception that a call ends with, or null if it has an answer.
	/// </summary>
	/// <remarks>
	/// It only depends on the run and the number of the call, so the machine code and the IL see the same. No call fails in every third run.
	/// </remarks>
	/// <param name="seed">The run.</param>
	/// <param name="number">The number of the call in the run.</param>
	internal static string? FindFailure(int seed, int number)
	{
		uint dice = unchecked((uint)(seed * 7919 + number + 1) * 2654435761u) >> 8;
		return seed % 3 != 0 && dice % 5 == 0 ? Failing[dice / 5 % Failing.Length] : null;
	}

	/// <summary>
	/// Writes down the calls of a method in place of running it.
	/// </summary>
	/// <returns>False if that was already so, or if the method has no code.</returns>
	public bool TryRecordAlways(WitnessMethod method)
	{
		if (method.Address == 0 || recorded.ContainsKey(method.Address) || machine.FindFunction(method.Address) is not null)
		{
			return false;
		}
		recorded.Add(method.Address, method);
		machine.Replace(method.Address, new NativeFunction(method.ToString(), m =>
		{
			Record(method.ToString(), FindInstance(method));
			return FunctionEnd.Return;
		}));
		return true;
	}

	/// <summary>
	/// Runs the code of a method again and does not write its calls down any more.
	/// </summary>
	public void StopRecording(string name)
	{
		foreach (ulong address in recorded.Where(r => r.Value.ToString() == name).Select(r => r.Key).ToArray())
		{
			recorded.Remove(address);
			machine.RemoveReplacement(address);
		}
	}

	/// <summary>
	/// The methods whose calls are written down in place of running them.
	/// </summary>
	public IEnumerable<string> RecordedMethods => recorded.Values.Select(m => m.ToString());

	/// <summary>
	/// Several versions of a generic method can have the same code. The last argument tells which one it is.
	/// </summary>
	private WitnessMethod FindInstance(WitnessMethod method)
	{
		int index = method.Parameters.Length + (method.IsStatic ? 0 : 1) + (CallingConvention.HasResultPlace(method) ? 1 : 0);
		return structures.FindMethod(machine.GetArgument(index)) is { } known && known.Address == method.Address ? known : method;
	}

	/// <summary>
	/// Whether calls of the code at an address are only written down.
	/// </summary>
	public bool IsRecorded(ulong address)
	{
		return recorded.ContainsKey(address);
	}

	private void RunEngine(WitnessMethod method)
	{
		switch (method.FullName)
		{
			case "UnityEngine.Object::GetOffsetOfInstanceIDInCPlusPlusObject":
				machine.Processor.Result = NumberOffset;
				return;
			case "UnityEngine.Object::CurrentThreadIsMainThread":
				machine.Processor.Result = 1;
				return;
			case "UnityEngine.Component::GetComponentFastPath" or "UnityEngine.GameObject::GetComponentFastPath" or "UnityEngine.GameObject::TryGetComponentFastPath":
				RunComponentSearch(method);
				return;
		}
		if (!method.IsStatic && machine.GetArgument(CallingConvention.HasResultPlace(method) ? 1 : 0) == 0)
		{
			// The engine refuses a call without an object, however the call was made.
			throw new ManagedException(structures.NewException("NullReferenceException"));
		}
		Record(method.FullName, method);
	}

	/// <summary>
	/// The generic methods for components pass the address behind a variable on the stack, and the engine writes the variable.
	/// </summary>
	private void RunComponentSearch(WitnessMethod method)
	{
		WitnessType wanted = structures.GetTypeOfObject(machine.Memory, machine.GetArgument(1));
		ulong place = machine.GetArgument(2) - sizeof(ulong);
		int number = calls.Count;
		KeepSnapshot(number);
		calls.Add(new LoggedCall(method.FullName, [BitConverter.GetBytes(machine.GetArgument(0)), BitConverter.GetBytes(machine.GetArgument(1))], [method.Owner, method.Parameters[0]], GetState()));
		WitnessWorld world = new(structures, machine.Memory, this, Hints, unchecked(Seed * 7919 + number + 1), IsFull);
		machine.Memory.Write(place, world.CreateBytes(wanted, 1));
		if (!method.Result.IsVoid)
		{
			machine.Processor.Result = machine.Memory.ReadNumber(place, sizeof(ulong)) != 0 ? 1UL : 0;
		}
	}

	private WitnessMethod? FindEngineMethod(string name)
	{
		int end = name.IndexOf('(', StringComparison.Ordinal);
		string plain = end < 0 ? name : name[..end];
		int separator = plain.LastIndexOf("::", StringComparison.Ordinal);
		if (separator < 0 || structures.Types.Find(null, plain[..separator].Replace('/', '+')) is not { } type)
		{
			return null;
		}
		Il2CppMethodDefinition[] candidates = [.. (type.Methods ?? []).Where(m => m.Name == plain[(separator + 2)..])];
		if (candidates.Length > 1 && end >= 0)
		{
			int count = name.EndsWith("()", StringComparison.Ordinal) ? 0 : name.Count(c => c == ',') + 1;
			candidates = [.. candidates.Where(m => m.parameterCount == count)];
		}
		return candidates.Length == 1 ? structures.Types.Get(candidates[0], structures.Types.Get(type, []), []) : null;
	}

	private static bool IsWrittenOnly(WitnessMethod method, int index)
	{
		const uint OutMark = 2;
		int parameter = method.IsStatic ? index : index - 1;
		return parameter >= 0 && method.Parameters[parameter].IsPlace && (method.Definition.InternalParameterTypes![parameter].Attrs & OutMark) != 0;
	}

	private void KeepSnapshot(int number)
	{
		if (number == SnapshotCall)
		{
			Snapshot = new MemorySnapshot(machine.Memory);
		}
	}

	/// <summary>
	/// A number for everything in the memory that the game can see.
	/// </summary>
	private ulong GetState()
	{
		XxHash3 hash = new();
		foreach (MemoryRegion region in machine.Memory.Regions.Where(r => r.Name is "heap" or "static field" or "library"))
		{
			foreach (int page in region.DirtyPages.Order())
			{
				hash.Append(region.GetPage(page));
			}
		}
		return hash.GetCurrentHashAsUInt64();
	}
}
