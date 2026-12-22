using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A local or argument, or a field of the structure in it, to which a managed pointer on the stack leads.
/// </summary>
/// <remarks>
/// Such a pointer cannot leave the method without being passed on, which the evaluator does not follow. So nothing else uses the slot, and
/// a store through the pointer simply gives it another value. It is not an effect.
/// </remarks>
/// <param name="Slot">The local or argument, which has no address in the machine code.</param>
/// <param name="Path">The fields from the outside to the inside, or an empty array for the whole slot.</param>
internal sealed record IlSlotPart(IlSlot Slot, ImmutableArray<ManagedField> Path)
{
	/// <summary>
	/// The type of the part.
	/// </summary>
	public ManagedType Type => Path.IsEmpty ? Slot.Type : Path[^1].Type;

	/// <summary>
	/// A field of the structure in this part.
	/// </summary>
	public IlSlotPart GetField(ManagedField field)
	{
		return new IlSlotPart(Slot, Path.Add(field));
	}

	/// <summary>
	/// The value of the part, with the width of its type.
	/// </summary>
	public Term Load(IlContext context)
	{
		Term value = context.ToLocation(Slot.Value!, Slot.Type);
		foreach (ManagedField field in Path)
		{
			value = context.Memory.GetField(value, field);
		}
		return value;
	}

	/// <summary>
	/// Gives the part another value.
	/// </summary>
	public void Store(IlContext context, Term value)
	{
		Term whole = Path.IsEmpty ? value : context.Memory.SetField(Slot.Value!.Term, Path, value);
		Slot.Value = context.FromLocation(whole, Slot.Type);
	}
}
