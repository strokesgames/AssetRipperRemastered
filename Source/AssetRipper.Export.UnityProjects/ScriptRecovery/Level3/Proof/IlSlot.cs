using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// An IL argument or local.
/// </summary>
internal sealed class IlSlot
{
	/// <summary>
	/// The declared type.
	/// </summary>
	public ManagedType Type { get; }

	/// <summary>
	/// The address, if the slot stands for a <see cref="FrameVariable"/>, or null. Its value is then in memory and not in
	/// <see cref="Value"/>.
	/// </summary>
	public Term? Address { get; private set; }

	/// <summary>
	/// The value, in the form it has on the stack. It is null if the slot has an address.
	/// </summary>
	public IlValue? Value { get; set; }

	public IlSlot(ManagedType type, IlValue value)
	{
		Type = type;
		Value = value;
	}

	public IlSlot(ManagedType type, Term address)
	{
		Type = type;
		Address = address;
	}

	/// <summary>
	/// Gives the slot another variable, because nothing needs the old value any more.
	/// </summary>
	public void Move(Term address)
	{
		Address = Address is null ? throw new InvalidOperationException("The slot has no address.") : address;
	}
}
