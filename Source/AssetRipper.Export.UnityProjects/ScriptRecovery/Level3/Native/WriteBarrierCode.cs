using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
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
/// It is found once for each game and never changes.
/// </para>
/// </remarks>
internal sealed class WriteBarrierCode
{
	private const int MaximumInstructions = 64;
	private const int MaximumInstructionLength = 15;
	private readonly ImmutableArray<Instruction> instructions;

	/// <summary>
	/// The address of the variable that says whether marks are needed at all.
	/// </summary>
	public ulong Flag { get; }

	private WriteBarrierCode(ulong flag, ImmutableArray<Instruction> instructions)
	{
		Flag = flag;
		this.instructions = instructions;
	}

	/// <summary>
	/// Reads the code of every write barrier that has the known form.
	/// </summary>
	public static ImmutableArray<WriteBarrierCode> FindAll(LifterServices services)
	{
		return [.. services.Helpers.GetAll(HelperRole.WriteBarrier).Select(h => Read(services.Image, h.Address)).OfType<WriteBarrierCode>()];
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
		foreach (Instruction instruction in instructions)
		{
			if (!marks.TryExecute(state, new Table(marks), instruction))
			{
				X86Semantics.Execute(terms, state, new Table(marks), instruction);
			}
		}
		return marks;
	}

	/// <summary>
	/// Follows the code from the start to the return on the way where marks are needed.
	/// </summary>
	private static WriteBarrierCode? Read(INativeImage image, ulong address)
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
				case FlowControl.Next when instruction is { Mnemonic: Mnemonic.Cmp, IsIPRelativeMemoryOperand: true } && instruction.GetImmediate(1) == 0:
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
					return new WriteBarrierCode(flag.Value, instructions.ToImmutable());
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
	/// The memory that the barrier may use: its table, and nothing else.
	/// </summary>
	private sealed class Table : INativeMemory
	{
		private readonly WriteBarrierMarks marks;

		public Table(WriteBarrierMarks marks)
		{
			this.marks = marks;
		}

		public Term Load(NativeState state, ulong origin, Term address, int width)
		{
			return WriteBarrierMarks.IsInTable(address) ? marks.Load(address, width) : throw new StubException(StubReason.UnknownNativeFunction, "write barrier");
		}

		public void Store(NativeState state, ulong origin, Term address, Term value)
		{
			if (!WriteBarrierMarks.IsInTable(address))
			{
				throw new StubException(StubReason.UnknownNativeFunction, "write barrier");
			}
			marks.Store(address, value);
		}
	}
}
