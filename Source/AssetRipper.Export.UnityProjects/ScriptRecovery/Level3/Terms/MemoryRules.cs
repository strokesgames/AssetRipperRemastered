using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

/// <summary>
/// Decides which stores a load can see.
/// </summary>
/// <remarks>
/// <para>
/// A load remembers every earlier store of its epoch that may have changed the location, so two loads are the same only if the same
/// stores may have changed them. A store that certainly does not touch the location is left out, and the value of a store that
/// certainly is the last one to the location is returned directly.
/// </para>
/// <para>
/// Two locations are certainly different only if they are different fields, different kinds of memory, elements with different
/// indices, or different frame variables. A location behind a <c>ref</c>, which includes the fields of a structure's own
/// <c>this</c>, may be any location outside the frame, and fields of a type with an explicit layout may overlap.
/// </para>
/// </remarks>
internal static class MemoryRules
{
	private static readonly List<ManagedField> NoFields = [];

	public static Term Load(TermFactory factory, Term memory, Term address, ManagedType type)
	{
		Stack<Term>? visible = null;
		bool isKnown = false;
		while (memory.Kind is TermKind.MemoryUpdate)
		{
			Term target = memory.Arguments[1];
			if (!isKnown && target == address && memory.Tag == type)
			{
				if (visible is null)
				{
					return memory.Arguments[2];
				}
				visible.Push(memory);
				isKnown = true;
			}
			else if (!isKnown && MayAlias(factory, target, address))
			{
				visible ??= [];
				visible.Push(memory);
			}
			memory = memory.Arguments[0];
		}
		foreach (Term update in visible ?? [])
		{
			memory = factory.MemoryUpdate(memory, update.Arguments[1], (ManagedType)update.Tag!, update.Arguments[2]);
		}
		return factory.Typed(TermKind.Load, UInt128.Zero, type, [memory, address]);
	}

	/// <summary>
	/// Whether two addresses of leaves may name memory that overlaps.
	/// </summary>
	public static bool MayAlias(TermFactory factory, Term a, Term b)
	{
		if (a == b)
		{
			return true;
		}
		Term rootA = GetRoot(a);
		Term rootB = GetRoot(b);
		bool isIndirectA = IsIndirect(rootA);
		bool isIndirectB = IsIndirect(rootB);
		if (isIndirectA || isIndirectB)
		{
			if (rootA == rootB)
			{
				return MayOverlap(a, b);
			}
			// An argument was made before the frame, so it cannot point into it.
			bool isOutside = (rootA.Kind is TermKind.Argument && rootB.Kind is TermKind.VariableAddress)
				|| (rootB.Kind is TermKind.Argument && rootA.Kind is TermKind.VariableAddress);
			return !isOutside;
		}
		if (rootA.Kind != rootB.Kind)
		{
			return false;
		}
		switch (rootA.Kind)
		{
			case TermKind.FieldAddress:
				ManagedField fieldA = (ManagedField)rootA.Tag!;
				ManagedField fieldB = (ManagedField)rootB.Tag!;
				if (fieldA == fieldB)
				{
					return MayOverlap(a, b);
				}
				// Instances of a generic class share code, so the same field can appear with different generic arguments.
				return fieldA.Definition == fieldB.Definition || fieldA.Owner.HasExplicitLayout || fieldB.Owner.HasExplicitLayout;
			case TermKind.ElementAddress:
				// With different indices it does not matter whether the arrays are the same.
				return !factory.Equal(rootA.Arguments[1], rootB.Arguments[1]).IsZero && MayOverlap(a, b);
			case TermKind.BoxedValueAddress:
				// Two references can be the same box.
				return true;
			default:
				return rootA.Value == rootB.Value && MayOverlap(a, b);
		}
	}

	/// <summary>
	/// Splits an address into where the memory comes from and the fields of nested structures on the way to the leaf.
	/// </summary>
	internal static (Term Root, List<ManagedField> Path) Split(Term address)
	{
		// Nearly all fields are fields of classes, for which there is nothing to remember.
		List<ManagedField>? path = null;
		while (address.Kind is TermKind.FieldAddress && address.Tag is ManagedField { IsStatic: false } field && field.Owner.Kind is not ManagedTypeKind.Reference)
		{
			path ??= [];
			path.Add(field);
			address = address.Arguments[0];
		}
		path?.Reverse();
		return (address, path ?? NoFields);
	}

	/// <summary>
	/// The address of the outermost structure that contains a place, or of the place itself.
	/// </summary>
	private static Term GetRoot(Term address)
	{
		while (address.Kind is TermKind.FieldAddress && address.Tag is ManagedField { IsStatic: false } field && field.Owner.Kind is not ManagedTypeKind.Reference)
		{
			address = address.Arguments[0];
		}
		return address;
	}

	/// <summary>
	/// Whether an address is a value whose origin is not known, such as a <c>ref</c> parameter.
	/// </summary>
	private static bool IsIndirect(Term root)
	{
		return root.Kind is not (TermKind.FieldAddress or TermKind.ElementAddress or TermKind.VariableAddress or TermKind.BoxedValueAddress);
	}

	/// <summary>
	/// Whether the paths of two addresses, from the same root or from roots that may be the same, may lead to overlapping memory.
	/// </summary>
	private static bool MayOverlap(Term first, Term second)
	{
		List<ManagedField> a = Split(first).Path;
		List<ManagedField> b = Split(second).Path;
		for (int i = 0; i < a.Count && i < b.Count; i++)
		{
			if (a[i] != b[i])
			{
				// Fields of different types mean that the same memory is seen as two types.
				return a[i].Owner != b[i].Owner || a[i].Owner.HasExplicitLayout;
			}
		}
		return true;
	}
}
