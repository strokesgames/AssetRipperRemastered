using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What ARM64 instructions do to a <see cref="TraceState"/>.
/// </summary>
/// <remarks>
/// The instructions have the same meaning as in a method. One without a meaning makes everything undefined that it writes.
/// </remarks>
internal static class Arm64TraceSemantics
{
	private const int AddressWidth = 64;

	/// <summary>
	/// Executes an instruction that is no jump, call or return.
	/// </summary>
	public static void Execute(TraceState state, in Arm64Code code)
	{
		Machine machine = new(state);
		switch (code.Operation)
		{
			case Arm64Operation.Barrier:
				state.Events.Add(new NativeBarrier());
				return;
			case Arm64Operation.LoadAcquire or Arm64Operation.LoadExclusive:
				// The order of memory accesses does not matter to a proof about a single thread.
				machine.WriteGeneral(code.Rd, machine.Load(machine.ReadGeneralOrStack(code.Rn, AddressWidth), code.AccessSize * 8));
				return;
			case Arm64Operation.StoreRelease:
				machine.Store(machine.ReadGeneralOrStack(code.Rn, AddressWidth), machine.ReadGeneral(code.Rd, code.AccessSize * 8));
				return;
			case Arm64Operation.StoreExclusive when IsUnchanged(machine, code):
				// Older processors read a number at once by writing it back, and try again if that fails. It makes no difference how often.
				machine.WriteGeneral(code.Rm, state.Terms.Constant(UInt128.Zero, 32));
				return;
			case Arm64Operation.DivideSigned or Arm64Operation.DivideUnsigned:
				Arm64IntegerSemantics.Divide(machine, code);
				return;
		}
		try
		{
			Arm64Semantics.Execute(machine, code);
		}
		catch (StubException exception) when (exception.Reason is StubReason.UnsupportedInstruction)
		{
			Forget(state, machine, code);
		}
	}

	/// <summary>
	/// The condition of a jump, which is undefined if it is not known.
	/// </summary>
	public static Term GetCondition(TraceState state, in Arm64Code code)
	{
		return Arm64Semantics.GetCondition(new Machine(state), code) ?? state.Terms.Undefined(1);
	}

	/// <summary>
	/// Whether a store writes what is there already.
	/// </summary>
	private static bool IsUnchanged(Machine machine, in Arm64Code code)
	{
		int width = code.AccessSize * 8;
		Term value = machine.ReadGeneral(code.Rd, width);
		return !value.Contains(TermContents.Undefined) && value == machine.Load(machine.ReadGeneralOrStack(code.Rn, AddressWidth), width);
	}

	/// <summary>
	/// Makes everything undefined that an instruction writes.
	/// </summary>
	private static void Forget(TraceState state, Machine machine, in Arm64Code code)
	{
		TermFactory terms = state.Terms;
		bool isUnknown = code.Operation is Arm64Operation.Unknown;
		foreach (NativeRegister register in isUnknown ? state.Registers.All.Where(r => r != state.Registers.StackPointer) : Arm64Registers.GetWritten(code))
		{
			state.Forget(register);
		}
		if (isUnknown || code.Operation is Arm64Operation.Atomic or Arm64Operation.StoreExclusive)
		{
			state.Store(isUnknown ? terms.Undefined(AddressWidth) : machine.ReadGeneralOrStack(code.Rn, AddressWidth), terms.Undefined(isUnknown ? AddressWidth : code.AccessSize * 8));
		}
		state.Flags = null;
	}

	/// <summary>
	/// The registers and the memory of a <see cref="TraceState"/>.
	/// </summary>
	private sealed class Machine : Arm64Machine
	{
		private readonly TraceState state;

		public override NativeFlags Flags
		{
			get => state.Flags ?? NativeFlags.CreateUndefined(Terms);
			set => state.Flags = value;
		}

		public Machine(TraceState state)
			: base(state.Terms)
		{
			this.state = state;
		}

		protected override Term Read(NativeRegister register)
		{
			return state.Get(register);
		}

		protected override void Write(NativeRegister register, Term value)
		{
			state.Set(register, value);
		}

		public override Term Load(Term address, int width)
		{
			return state.Load(address, width / 8);
		}

		public override void Store(Term address, Term value)
		{
			state.Store(address, value);
		}

		public override Term CreateImageAddress(ulong address)
		{
			return Terms.Constant(address, AddressWidth);
		}
	}
}
