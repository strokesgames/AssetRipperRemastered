using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The code of the runtime's write barrier, which compilers copy into the methods that store references.
/// </summary>
/// <remarks>
/// <para>
/// It looks whether the garbage collector works incrementally, which is a global variable, and then marks the page of the reference
/// in a table. Only code of this form is of use here; a barrier of any other form is only known by its address.
/// </para>
/// <para>
/// Usually generated code calls the barrier, and it is copied besides. If the linker optimizes the whole binary, which it does for the
/// compiler configuration <c>Master</c>, nothing calls it any more. Then the exported function that stores a reference and tells the
/// garbage collector contains a copy too, and that one shows what a barrier does.
/// </para>
/// <para>
/// It is found once for each game and never changes.
/// </para>
/// </remarks>
internal sealed class WriteBarrierCode
{
	/// <summary>
	/// The number of bits of the variable that says whether marks are needed.
	/// </summary>
	public const int FlagWidth = 32;

	private const int MaximumInstructions = 64;
	private const int MaximumInstructionLength = 15;
	private readonly ImmutableArray<Instruction> instructions;
	private readonly bool isStore;
	private readonly ConcurrentDictionary<ulong, bool> functions = new();

	/// <summary>
	/// The address of the variable that says whether marks are needed at all.
	/// </summary>
	public ulong Flag { get; }

	private WriteBarrierCode(ulong flag, ImmutableArray<Instruction> instructions, bool isStore)
	{
		Flag = flag;
		this.instructions = instructions;
		this.isStore = isStore;
	}

	/// <summary>
	/// Reads the code of every write barrier that has the known form.
	/// </summary>
	public static ImmutableArray<WriteBarrierCode> FindAll(LifterServices services)
	{
		List<WriteBarrierCode> result = [.. services.Helpers.GetAll(HelperRole.WriteBarrier).Select(h => Read(services.Image, h.Address, false)).OfType<WriteBarrierCode>()];
		if (services.Helpers.StoreFunction is { } address && Read(services.Image, address, true) is { } store && result.All(b => b.Flag != store.Flag) && store.IsBarrier(services))
		{
			result.Add(store);
		}
		return [.. result];
	}

	/// <summary>
	/// The marks that the barrier sets for a reference.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="address">The address of the reference.</param>
	public WriteBarrierMarks GetMarks(LifterServices services, TermFactory terms, Term address)
	{
		NativeState state = new(terms, new StackFrame(services.Convention.Registers.ReturnAddressSize, services.Convention.Registers.ReturnAddressSize), services.Convention.Registers);
		services.SetHelperArgument(state, 0, address);
		services.SetHelperArgument(state, 1, address);
		WriteBarrierMarks marks = new(terms);
		Table table = new(marks);
		if (isStore)
		{
			Term reference = terms.Runtime(new EntryRegister(services.GetHelperRegister(2)), 64);
			services.SetHelperArgument(state, 0, terms.Runtime(new EntryRegister(services.GetHelperRegister(0)), 64));
			services.SetHelperArgument(state, 2, reference);
			table.Expected = (address, reference);
		}
		foreach (Instruction instruction in instructions)
		{
			if (!marks.TryExecute(state, table, instruction))
			{
				X86Semantics.Execute(terms, state, table, instruction);
			}
		}
		return table.Expected is null ? marks : throw Refuse();
	}

	/// <summary>
	/// Whether another function does the same with the address it gets, as those do that call a barrier which nothing else leads to.
	/// </summary>
	public bool IsSameFunction(LifterServices services, ulong address)
	{
		return functions.GetOrAdd(address, a =>
		{
			if (Read(services.Image, a, false) is not { } other || other.Flag != Flag)
			{
				return false;
			}
			TermFactory terms = new(EngineLimits.Default);
			Term reference = terms.Runtime(new EntryRegister(services.GetHelperRegister(0)), 64);
			try
			{
				return GetMarks(services, terms, reference).IsSameAs(other.GetMarks(services, terms, reference));
			}
			catch (StubException)
			{
				return false;
			}
		});
	}

	/// <summary>
	/// Whether the function does what its name says for any address: it stores the reference there and sets marks, and nothing else.
	/// </summary>
	private bool IsBarrier(LifterServices services)
	{
		TermFactory terms = new(EngineLimits.Default);
		try
		{
			return !GetMarks(services, terms, terms.Runtime(new EntryRegister(services.GetHelperRegister(1)), 64)).IsEmpty;
		}
		catch (StubException)
		{
			return false;
		}
	}

	private static StubException Refuse()
	{
		return new StubException(StubReason.UnknownNativeFunction, "write barrier");
	}

	/// <summary>
	/// Follows the code from the start to the return on the way where marks are needed.
	/// </summary>
	private static WriteBarrierCode? Read(INativeImage image, ulong address, bool isStore)
	{
		ImmutableArray<Instruction>.Builder instructions = ImmutableArray.CreateBuilder<Instruction>();
		ulong? flag = null;
		ulong? tested = null;
		for (int i = 0; i < MaximumInstructions; i++)
		{
			if (!TryDecode(image, address, out Instruction instruction))
			{
				return null;
			}
			address = instruction.NextIP;
			switch (instruction.FlowControl)
			{
				case FlowControl.Next when instruction is { Mnemonic: Mnemonic.Cmp, IsIPRelativeMemoryOperand: true, MemorySize: MemorySize.UInt32 or MemorySize.Int32, Op1Kind: OpKind.Immediate8to32 or OpKind.Immediate32 } && instruction.GetImmediate(1) == 0:
					tested = instruction.IPRelativeMemoryAddress;
					break;
				case FlowControl.Next:
					instructions.Add(instruction);
					break;
				case FlowControl.UnconditionalBranch when instruction.Op0Kind is OpKind.NearBranch64:
					address = instruction.NearBranchTarget;
					break;
				case FlowControl.ConditionalBranch when flag is null && tested is not null && instruction.ConditionCode is ConditionCode.e or ConditionCode.ne:
					flag = tested;
					address = instruction.ConditionCode is ConditionCode.e ? address : instruction.NearBranchTarget;
					break;
				case FlowControl.ConditionalBranch when flag is not null && instruction.NearBranchTarget < instruction.IP:
					instructions.Add(instruction);
					break;
				case FlowControl.Return when flag is not null:
					return new WriteBarrierCode(flag.Value, instructions.ToImmutable(), isStore);
				default:
					return null;
			}
		}
		return null;
	}

	private static bool TryDecode(INativeImage image, ulong address, out Instruction instruction)
	{
		for (int length = MaximumInstructionLength; length > 0; length--)
		{
			byte[] bytes = new byte[length];
			if (image.TryRead(address, bytes))
			{
				Decoder.Create(64, new ByteArrayCodeReader(bytes), address).Decode(out instruction);
				return !instruction.IsInvalid;
			}
		}
		instruction = default;
		return false;
	}

	/// <summary>
	/// The memory that the barrier may use: its table, and nothing else besides the place where the reference is stored.
	/// </summary>
	private sealed class Table : INativeMemory
	{
		private readonly WriteBarrierMarks marks;

		/// <summary>
		/// The store that the function must still do, or null.
		/// </summary>
		public (Term Address, Term Value)? Expected { get; set; }

		public Table(WriteBarrierMarks marks)
		{
			this.marks = marks;
		}

		public Term Load(NativeState state, ulong origin, Term address, int width)
		{
			return WriteBarrierMarks.IsInTable(address) ? marks.Load(address, width) : throw Refuse();
		}

		public void Store(NativeState state, ulong origin, Term address, Term value)
		{
			if (WriteBarrierMarks.IsInTable(address))
			{
				marks.Store(address, value);
				return;
			}
			if (Expected is not { } expected || address != expected.Address || value != expected.Value)
			{
				throw Refuse();
			}
			Expected = null;
		}
	}
}
