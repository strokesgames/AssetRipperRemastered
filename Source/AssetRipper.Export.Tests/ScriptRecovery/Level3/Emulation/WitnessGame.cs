using AsmResolver.DotNet.Code.Cil;
using LibCpp2IL;
using LibCpp2IL.BinaryStructures;
using System.Globalization;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A game whose machine code can run next to IL code for the same methods.
/// </summary>
/// <remarks>
/// The engine of Level 3 and its proof read machine code with the same classes, so one mistake there could deceive both. Nothing of them is
/// used here. The game itself never starts: its bytes are data for <see cref="EmulatedMachine"/>, and nothing in there can reach a file, the
/// network or another process.
/// </remarks>
internal sealed class WitnessGame
{
	private const long Budget = 400_000;
	private const int MaximumRestarts = 60;
	private const int MaximumExtraRuns = 6;
	private const int MaximumFailures = 8;
	private const int FirstRuns = 3;
	private const int MaximumStops = 4;

	private readonly IlMachine il;
	private readonly RuntimeFunctions functions;
	private readonly EngineBorder border;
	private readonly HashSet<string> neverRecorded = new(StringComparer.Ordinal);

	/// <summary>
	/// The machine.
	/// </summary>
	public EmulatedMachine Machine { get; }

	/// <summary>
	/// The structures of the runtime.
	/// </summary>
	public RuntimeStructures Structures { get; }

	/// <summary>
	/// The types of the game.
	/// </summary>
	public WitnessTypes Types { get; }

	/// <summary>
	/// Finds what IL code names.
	/// </summary>
	public IlReferences References { get; }

	/// <summary>
	/// Chooses the arguments of generic methods.
	/// </summary>
	public GenericInstances Instances { get; }

	/// <summary>
	/// The functions of the runtime.
	/// </summary>
	public RuntimeFunctions Functions => functions;

	/// <summary>
	/// Everything that the witness does not run.
	/// </summary>
	public EngineBorder Border => border;

	/// <param name="binary">The bytes of the library of the game.</param>
	/// <param name="context">The metadata of the game.</param>
	public WitnessGame(byte[] binary, LibCpp2IlContext context)
	{
		Machine = new EmulatedMachine(new GameImage(binary));
		Types = new WitnessTypes(context);
		Structures = new RuntimeStructures(Machine, Types);
		border = new EngineBorder(Machine, Structures);
		functions = new RuntimeFunctions(Machine, Structures, border);
		il = new IlMachine(Machine, Structures);
		References = new IlReferences(Types);
		Instances = new GenericInstances(Types, Structures);
	}

	/// <summary>
	/// Runs the machine code of a method next to IL code for it.
	/// </summary>
	/// <param name="method">The method, with arguments if it is generic.</param>
	/// <param name="body">The IL code.</param>
	/// <param name="runs">How often to run it, each time with other values.</param>
	public WitnessResult Compare(WitnessMethod method, CilMethodBody body, int runs)
	{
		try
		{
			return Compare(method, new IlBody(body, References, Types, method.Owner.Arguments, method.Arguments), runs);
		}
		catch (NotPossibleException exception)
		{
			WitnessResult result = new();
			result.AddUnknown(exception.Reason, exception.Message);
			return result;
		}
	}

	/// <summary>
	/// Runs the machine code of a method next to IL code for it.
	/// </summary>
	public WitnessResult Compare(WitnessMethod method, IlBody code, int runs)
	{
		WitnessResult result = new();
		if (method.Address == 0)
		{
			result.AddUnknown("a method without machine code", method.ToString());
			return result;
		}
		NativeFunction? replacement = Machine.RemoveReplacement(method.Address);
		try
		{
			Compare(method, code, runs, result);
		}
		finally
		{
			// Another method can need what one of these really does.
			foreach (string name in border.RecordedMethods.ToArray())
			{
				border.StopRecording(name);
			}
			neverRecorded.Clear();
			if (replacement is not null)
			{
				Machine.Replace(method.Address, replacement);
			}
			Machine.BlockListener = null;
			Machine.Processor.ComparisonListener = null;
		}
		return result;
	}

	private void Compare(WitnessMethod method, IlBody code, int runs, WitnessResult result)
	{
		WitnessHints hints = new();
		AddHints(hints, code);
		CodeWatcher watcher = new(Machine, method.Address);
		result.Instructions = code.Steps.Length;
		int failures = 0;
		int known = 0;
		int lastNews = 0;
		for (int seed = 0; seed < runs * MaximumExtraRuns && result.Difference is null && failures < MaximumFailures; seed++)
		{
			int count = code.Reached.Count(r => r) + watcher.Ways;
			if (count > known)
			{
				known = count;
				lastNews = seed;
			}
			bool isComplete = !code.FindMissing().Any() && watcher.Ways == 2 * watcher.Jumps;
			if (seed >= runs && (isComplete || seed - lastNews > runs))
			{
				break;
			}
			// If every run ends with an exception, it is mostly because something is null.
			border.IsFull = result.Finished >= FirstRuns && result.Thrown * 2 > result.Finished;
			bool isEndless = result.Finished == 0 && result.Stopped >= MaximumStops;
			try
			{
				WitnessOutcome first = Repeat(seed, hints, () => RunMachineCode(method, hints, watcher, seed, -1), watcher, isEndless);
				WitnessOutcome second = Repeat(seed, hints, () => RunIl(method, code, hints, seed, -1), null, isEndless);
				Judge(method, code, hints, watcher, seed, first, second, result);
				hints.AddNumbers(watcher.Found);
				failures = 0;
			}
			catch (NotPossibleException exception)
			{
				result.AddUnknown(exception.Reason, exception.Message);
				failures++;
			}
			catch (BudgetException exception)
			{
				if (exception.IsShared)
				{
					result.AddUnknown(exception.Message, exception.Message);
				}
				result.Stopped++;
				failures++;
			}
			catch (StaleRunException)
			{
				// The first version ran with other rules than the second one.
				seed--;
			}
		}
		result.Missing = [.. code.FindMissing()];
		result.Jumps = watcher.Jumps;
		result.BothWays = watcher.Ways - watcher.Jumps;
		Reset();
	}

	/// <summary>
	/// The rules have changed between the two versions, so both have to run again.
	/// </summary>
	private sealed class StaleRunException : Exception;

	/// <summary>
	/// Runs one version. If something was missing that has to be there from the start, it runs again.
	/// </summary>
	/// <param name="seed">Decides about all values.</param>
	/// <param name="hints">What the runs have found out about the method.</param>
	/// <param name="run">Runs the version.</param>
	/// <param name="watcher">Watches the machine code, or null for IL code.</param>
	/// <param name="isEndless">Whether no run has come to an end so far. Then the called method that takes so long is written down and not run.</param>
	private WitnessOutcome Repeat(int seed, WitnessHints hints, Func<WitnessOutcome> run, CodeWatcher? watcher, bool isEndless)
	{
		bool hasChanged = false;
		for (int i = 0; i < MaximumRestarts; i++)
		{
			try
			{
				WitnessOutcome outcome = run.Invoke();
				return hasChanged && watcher is null ? throw new StaleRunException() : outcome;
			}
			catch (RestartException exception)
			{
				Reset();
				Structures.StaticRequest = type =>
				{
					if (!hints.Statics.Contains(type))
					{
						hints.Statics.Add(type);
						hasChanged = true;
					}
				};
				exception.Prepare.Invoke();
				Reset();
			}
			catch (Exception exception) when (exception is NotPossibleException || isEndless && exception is BudgetException { IsShared: false })
			{
				// A method that the witness cannot run can still be written down like a function of the engine.
				WitnessMethod? called = watcher is null ? il.Calling : watcher.FindCalled(Types);
				if (called is null ? watcher is null || !functions.TryReplaceThrow(watcher.Called) : neverRecorded.Contains(called.ToString()) || !border.TryRecordAlways(called))
				{
					throw;
				}
				hasChanged = true;
			}
		}
		throw new NotPossibleException("too many things that were missing");
	}

	/// <summary>
	/// Goes back to the state between two runs, after one of them ended in an unexpected way.
	/// </summary>
	public void Restart()
	{
		Structures.IsPreparing = false;
		Reset();
	}

	private void Reset()
	{
		Machine.Memory.Restore();
		Machine.Reset();
		Structures.Reset();
		border.Reset();
		il.Reset();
	}

	private NativeValue[] Prepare(WitnessMethod method, WitnessHints hints, int seed, int snapshot)
	{
		Reset();
		border.Hints = hints;
		border.Seed = seed;
		border.SnapshotCall = snapshot;
		Machine.Budget = Budget;
		WitnessWorld world = new(Structures, Machine.Memory, border, hints, seed, border.IsFull);
		// The object comes first, because later values may refer to it.
		List<NativeValue> arguments = [];
		if (!method.IsStatic)
		{
			arguments.Add(world.CreateTarget(method));
		}
		arguments.AddRange(method.Parameters.Select(world.CreateArgument));
		foreach (WitnessType type in hints.Statics)
		{
			world.FillStatics(type);
		}
		return [.. arguments];
	}

	private WitnessOutcome RunMachineCode(WitnessMethod method, WitnessHints hints, CodeWatcher watcher, int seed, int snapshot)
	{
		NativeValue[] arguments = Prepare(method, hints, seed, snapshot);
		watcher.Start();
		try
		{
			return Run(() => il.CallCode(method, arguments));
		}
		finally
		{
			Machine.BlockListener = null;
			Machine.Processor.ComparisonListener = null;
		}
	}

	private WitnessOutcome RunIl(WitnessMethod method, IlBody code, WitnessHints hints, int seed, int snapshot)
	{
		NativeValue[] arguments = Prepare(method, hints, seed, snapshot);
		return Run(() => il.Run(code, method, arguments));
	}

	private WitnessOutcome Run(Func<NativeValue> run)
	{
		NativeValue result = default;
		ulong exception = 0;
		BadAddressException? crash = null;
		try
		{
			result = run.Invoke();
		}
		catch (ManagedException thrown)
		{
			exception = thrown.Address;
		}
		catch (BadAddressException bad)
		{
			crash = bad;
		}
		// The numbers of the delegates belong to this run.
		Dictionary<ulong, int> delegates = border.CopyDelegates();
		return new WitnessOutcome(result, exception, crash, new MemorySnapshot(Machine.Memory), [.. border.Calls], a => delegates.TryGetValue(a, out int number) ? number : null, border.Snapshot);
	}

	private void Judge(WitnessMethod method, IlBody code, WitnessHints hints, CodeWatcher watcher, int seed, WitnessOutcome first, WitnessOutcome second, WitnessResult result)
	{
		if (FindDifference(method, hints, seed, first, second) is { } difference)
		{
			// The native compiler can put a method into its caller. Then only one version calls it, and it has to run in both.
			string[] recorded = [.. first.Calls.Concat(second.Calls).Select(c => c.Name).Distinct().Intersect(border.RecordedMethods)];
			if (recorded.Length > 0 && recorded.Any(neverRecorded.Add))
			{
				foreach (string name in recorded)
				{
					border.StopRecording(name);
				}
				throw new StaleRunException();
			}
			result.Difference = $"run {seed} with ({DescribeArguments(method, hints, seed)}): {difference}";
			result.DifferentCalls = ([.. first.Calls.Select(c => c.Name)], [.. second.Calls.Select(c => c.Name)]);
			return;
		}
		if (first.Crash is { } crash)
		{
			// The real game does not do that, so something is missing in what both versions call.
			result.AddUnknown("memory that does not exist, in both versions", $"{crash.Address:X} at {crash.Position:X}");
			return;
		}
		result.Finished++;
		if (first.Exception != 0)
		{
			result.Thrown++;
		}
		if (result.OtherOrder is null && FindOtherOrder(method, code, hints, watcher, seed, first, second) is { } order)
		{
			result.OtherOrder = $"run {seed}: {order}";
		}
	}

	private string? FindDifference(WitnessMethod method, WitnessHints hints, int seed, WitnessOutcome first, WitnessOutcome second)
	{
		OutcomeComparer comparer = new(Structures, first.Memory, second.Memory);
		if (first.HasCrashed != second.HasCrashed)
		{
			BadAddressException crash = (first.Crash ?? second.Crash)!;
			return $"only the {(first.HasCrashed ? "machine code" : "IL code")} uses memory that does not exist: {crash.Address:X} at {crash.Position:X}";
		}
		if ((first.Exception != 0) != (second.Exception != 0))
		{
			return $"result: {DescribeEnd(first)} instead of {DescribeEnd(second)}";
		}
		string? difference = first.Exception != 0
			? comparer.Compare(Types.ObjectType, BitConverter.GetBytes(first.Exception), BitConverter.GetBytes(second.Exception), "exception")
			: method.Result.IsVoid || first.HasCrashed ? null : comparer.Compare(method.Result, first.Result.ToBytes(method.Result), second.Result.ToBytes(method.Result), "result");
		difference ??= CompareCalls(comparer, first.Calls, second.Calls);
		return difference ?? CompareWorld(method, hints, seed, comparer);
	}

	private static string? CompareCalls(OutcomeComparer comparer, LoggedCall[] first, LoggedCall[] second)
	{
		for (int i = 0; i < Math.Min(first.Length, second.Length); i++)
		{
			if (first[i].Name != second[i].Name)
			{
				return $"call {i}: {first[i].Name} instead of {second[i].Name}";
			}
			for (int j = 0; j < first[i].Types.Length; j++)
			{
				if (first[i].Arguments[j].Length > 0 && comparer.Compare(first[i].Types[j], first[i].Arguments[j], second[i].Arguments[j], $"argument {j} of call {i}, {first[i].Name}") is { } difference)
				{
					return difference;
				}
			}
		}
		return first.Length == second.Length ? null
			: first.Length > second.Length ? $"call {second.Length}: only the machine code calls {first[second.Length].Name}" : $"call {first.Length}: only the IL code calls {second[first.Length].Name}";
	}

	/// <summary>
	/// Compares the objects that were there before the run, and the static fields.
	/// </summary>
	private string? CompareWorld(WitnessMethod method, WitnessHints hints, int seed, OutcomeComparer comparer)
	{
		// The same seed gives the same addresses.
		NativeValue[] arguments = Prepare(method, hints, seed, -1);
		WitnessType[] types = CallingConvention.GetArgumentTypes(method, Types);
		for (int i = 0; i < types.Length; i++)
		{
			string path = method.IsStatic ? $"argument {i}" : i == 0 ? "this" : $"argument {i - 1}";
			string? difference = types[i].IsPlace ? comparer.Compare(types[i].Element!, arguments[i].Bits, path)
				: types[i].IsReference ? comparer.Compare(types[i], BitConverter.GetBytes(arguments[i].Bits), BitConverter.GetBytes(arguments[i].Bits), path) : null;
			if (difference is not null)
			{
				return difference;
			}
		}
		foreach (WitnessType type in hints.Statics)
		{
			foreach (WitnessField field in type.Fields.Where(f => f.IsStatic && !f.IsConstant && !f.IsOfThread))
			{
				if (comparer.Compare(field.Type, Structures.GetStatics(type) + (uint)field.Offset, $"{type.Name}::{field.Name}") is { } difference)
				{
					return difference;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Looks for a call that saw other objects. The numbers for the state are only a hint, because new objects can be at other places.
	/// </summary>
	private string? FindOtherOrder(WitnessMethod method, IlBody code, WitnessHints hints, CodeWatcher watcher, int seed, WitnessOutcome first, WitnessOutcome second)
	{
		int call = Enumerable.Range(0, first.Calls.Length).FirstOrDefault(i => first.Calls[i].State != second.Calls[i].State, -1);
		if (call < 0)
		{
			return null;
		}
		MemorySnapshot? a = RunMachineCode(method, hints, watcher, seed, call).Snapshot;
		MemorySnapshot? b = RunIl(method, code, hints, seed, call).Snapshot;
		return a is null || b is null ? null : CompareWorld(method, hints, seed, new OutcomeComparer(Structures, a, b)) is { } difference ? $"before call {call}, {first.Calls[call].Name}: {difference}" : null;
	}

	/// <summary>
	/// The numbers that a run has started with, and whether an object was null.
	/// </summary>
	private string DescribeArguments(WitnessMethod method, WitnessHints hints, int seed)
	{
		NativeValue[] arguments = Prepare(method, hints, seed, -1);
		WitnessType[] types = CallingConvention.GetArgumentTypes(method, Types);
		return string.Join(", ", arguments.Zip(types, (a, t) => t.IsReference || t.IsPlace ? a.Bits == 0 ? "null" : "object"
			: a.IsReal ? a.Real.ToString("R", CultureInfo.InvariantCulture)
			: a.Bytes is { } bytes ? $"[{string.Join(' ', t.Fields.Where(f => !f.IsStatic).Select(f => f.Type.Kind is Il2CppTypeEnum.IL2CPP_TYPE_R4 ? BitConverter.ToSingle(bytes, f.Offset).ToString("R", CultureInfo.InvariantCulture) : "?"))}]"
			: a.Int64.ToString(CultureInfo.InvariantCulture)));
	}

	private string DescribeEnd(WitnessOutcome outcome)
	{
		return outcome.Exception == 0 ? "no exception" : Structures.GetObjectType(outcome.Memory, outcome.Exception).Name;
	}

	private static void AddHints(WitnessHints hints, IlBody code)
	{
		foreach (IlBody.Step step in code.Steps)
		{
			switch (step.Operand)
			{
				case int number when step.Code.ToString().StartsWith("Ldc_", StringComparison.Ordinal):
					hints.Integers.Add(number);
					break;
				case long number:
					hints.Integers.Add(number);
					break;
				case float number when !float.IsNaN(number):
					hints.Reals.Add(number);
					break;
				case double number when !double.IsNaN(number):
					hints.Reals.Add(number);
					break;
				case string text:
					hints.Texts.Add(text);
					break;
				case int[] targets:
					hints.Integers.Add(targets.Length - 1);
					break;
				case WitnessType type when step.Code is AsmResolver.PE.DotNet.Cil.CilCode.Isinst or AsmResolver.PE.DotNet.Cil.CilCode.Castclass or AsmResolver.PE.DotNet.Cil.CilCode.Unbox or AsmResolver.PE.DotNet.Cil.CilCode.Unbox_Any:
					hints.Casts.Add(type);
					break;
			}
		}
	}
}
