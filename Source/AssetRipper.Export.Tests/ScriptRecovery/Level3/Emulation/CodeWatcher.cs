using Iced.Intel;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Watches the machine code of one method while it runs: which way its jumps go, what it compares, and which other method it calls.
/// </summary>
internal sealed class CodeWatcher
{
	private readonly EmulatedMachine machine;
	private readonly ulong start;
	private readonly HashSet<(ulong From, ulong To)> ways = [];
	private readonly HashSet<ulong> jumps = [];
	private readonly Dictionary<ulong, bool> own = [];
	private ulong last;
	private ulong called;

	/// <summary>
	/// The conditional jumps that ran.
	/// </summary>
	public int Jumps => jumps.Count;

	/// <summary>
	/// The ways that they went, two for each at most.
	/// </summary>
	public int Ways => ways.Count;

	/// <summary>
	/// The address of the function that the method was calling at the end, or 0.
	/// </summary>
	public ulong Called => called;

	/// <summary>
	/// The values that the method compares. They are for later runs, because two versions of one run need the same values.
	/// </summary>
	public WitnessHints Found { get; } = new();

	/// <param name="machine">The machine.</param>
	/// <param name="start">The address of the method.</param>
	public CodeWatcher(EmulatedMachine machine, ulong start)
	{
		this.machine = machine;
		this.start = start;
	}

	/// <summary>
	/// Begins to watch.
	/// </summary>
	public void Start()
	{
		last = 0;
		called = 0;
		machine.BlockListener = Hear;
		machine.Processor.ComparisonListener = (a, b, size, isReal) =>
		{
			if (called == 0)
			{
				Found.AddComparison(a, b, size, isReal);
			}
		};
	}

	/// <summary>
	/// The method that the watched one was calling at the end, or null if it was running its own code or a function of the runtime.
	/// </summary>
	public WitnessMethod? FindCalled(WitnessTypes types)
	{
		return called == 0 ? null : types.FindMethodAt(called);
	}

	private void Hear(ulong address)
	{
		if (!IsOwn(address))
		{
			called = called == 0 ? address : called;
			return;
		}
		if (called == 0 && last != 0 && machine.FindLastInstruction(last) is { } instruction && instruction.Condition is not ConditionCode.None)
		{
			jumps.Add(last);
			ways.Add((last, address));
		}
		called = 0;
		last = address;
	}

	private bool IsOwn(ulong address)
	{
		if (!own.TryGetValue(address, out bool result))
		{
			result = address == start || machine.Image.FindFunctionStart(address) is { } function && function == start;
			own.Add(address, result);
		}
		return result;
	}
}
