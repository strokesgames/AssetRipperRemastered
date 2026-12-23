using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The registers and the memory of a method for one of its instructions.
/// </summary>
internal sealed class Arm64State : Arm64Machine
{
	private readonly NativeState state;
	private readonly INativeMemory? memory;
	private readonly ulong origin;

	/// <inheritdoc/>
	public override NativeFlags Flags
	{
		get => state.Flags;
		set => state.Flags = value;
	}

	/// <param name="terms">The factory of the method.</param>
	/// <param name="state">The registers and flags.</param>
	/// <param name="memory">The memory, or null for an instruction that does not use it.</param>
	/// <param name="origin">The address of the instruction.</param>
	public Arm64State(TermFactory terms, NativeState state, INativeMemory? memory, ulong origin)
		: base(terms)
	{
		this.state = state;
		this.memory = memory;
		this.origin = origin;
	}

	/// <inheritdoc/>
	protected override Term Read(NativeRegister register)
	{
		return state.Read(register);
	}

	/// <inheritdoc/>
	protected override void Write(NativeRegister register, Term value)
	{
		state.Write(register, value);
	}

	/// <inheritdoc/>
	public override Term Load(Term address, int width)
	{
		return GetMemory().Load(state, origin, address, width);
	}

	/// <inheritdoc/>
	public override void Store(Term address, Term value)
	{
		GetMemory().Store(state, origin, address, value);
	}

	/// <inheritdoc/>
	public override Term CreateImageAddress(ulong address)
	{
		return RuntimeValue.CreateImageAddress(Terms, address);
	}

	private INativeMemory GetMemory()
	{
		return memory ?? throw new InvalidOperationException("The instruction does not use memory.");
	}
}
