using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the location that an address means, as the fields that lead to it.
/// </summary>
/// <remarks>
/// <para>
/// In machine code, the address of a structure and that of its first field are the same number. Which one is meant depends on the type
/// that the address is used for: that of a parameter, of <c>this</c> or of a return value.
/// </para>
/// <para>
/// A by-reference to a single value has no fields, so the location is the by-reference itself.
/// </para>
/// </remarks>
internal sealed class AddressResolver
{
	private const int ReferenceSize = 8;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private readonly KnownTypes knownTypes;
	private readonly ITypeLayout types;

	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="recorder">The effects of the block.</param>
	/// <param name="knownTypes">The types of the values in the block.</param>
	public AddressResolver(LifterServices services, TermFactory terms, EffectRecorder recorder, KnownTypes knownTypes)
	{
		this.services = services;
		this.terms = terms;
		this.recorder = recorder;
		this.knownTypes = knownTypes;
		types = services.Types;
	}

	/// <summary>
	/// The array that an address points into, or null.
	/// </summary>
	public Term? FindArray(Term address)
	{
		if (address.Kind is not TermKind.Linear)
		{
			return IsArray(address) ? address : null;
		}
		for (int i = 0; i < address.Arguments.Length; i++)
		{
			if (address.Factors[i] == UInt128.One && IsArray(address.Arguments[i]))
			{
				return address.Arguments[i];
			}
		}
		return null;
	}

	/// <summary>
	/// The type of the elements of an array.
	/// </summary>
	public ManagedType GetElementType(Term array)
	{
		return knownTypes.Find(array)!.ElementType!;
	}

	/// <summary>
	/// The address of a location of a type.
	/// </summary>
	/// <param name="address">The address in the machine code.</param>
	/// <param name="element">The type of the location.</param>
	/// <returns>
	/// The address as a by-reference to the type, or null if there certainly is a location of another type. An address on the stack and
	/// everything that is no address comes back unchanged.
	/// </returns>
	/// <exception cref="StubException">It is not known what is at the address.</exception>
	public Term? Find(Term address, ManagedType element)
	{
		if (!IsPointer(address) || address.Contains(TermContents.StackAddress | TermContents.Undefined))
		{
			return address;
		}
		if (FindArray(address) is { } array)
		{
			ManagedType arrayElement = GetElementType(array);
			(Term location, int start) = ElementAccess.Find(services, terms, recorder, array, arrayElement, terms.Subtract(address, array));
			return arrayElement == element && start == 0 ? location : Find(location, FindReferencedLeaves(arrayElement, start, GetSize(element)), arrayElement, start, element);
		}
		(Term target, int offset) = ManagedMemory.Split(address);
		if (target is { Kind: TermKind.Runtime, Tag: RuntimeValue value })
		{
			return value is { Kind: RuntimeValueKind.StaticFields, Subject: ManagedType owner }
				? Find(null, types.FindStaticLeaves(owner, offset, GetSize(element)), owner, offset, element)
				: throw value.ToException();
		}
		if (knownTypes.Find(target) is not { } type)
		{
			throw new StubException(StubReason.UntypedMemory, target.Kind.ToString());
		}
		if (FindFirstCharacter(target, type, offset, element) is { } character)
		{
			return character;
		}
		switch (type.Kind)
		{
			case ManagedTypeKind.ByReference when type.ElementType == element && offset == 0:
				return target;
			case ManagedTypeKind.ByReference:
				return Find(target, FindReferencedLeaves(type.ElementType!, offset, GetSize(element)), type, offset, element);
			case ManagedTypeKind.Reference when offset > 0:
				return Find(target, types.FindInstanceLeaves(type, offset, GetSize(element)), type, offset, element);
			default:
				// An object is not a location inside itself.
				return null;
		}
	}

	/// <summary>
	/// The field or element at an address that holds a reference, or null if nothing is known about the address.
	/// </summary>
	/// <exception cref="StubException">The address is not understood.</exception>
	public (Term Location, ManagedType Type)? FindReference(Term address)
	{
		if (!IsPointer(address) || address.Contains(TermContents.StackAddress | TermContents.Undefined) || FindArray(address) is not null)
		{
			return null;
		}
		(Term target, int offset) = ManagedMemory.Split(address);
		bool isStatic = target is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.StaticFields } };
		ImmutableArray<LayoutLeaf>? leaves = isStatic
			? types.FindStaticLeaves((ManagedType)((RuntimeValue)target.Tag!).Subject!, offset, ReferenceSize)
			: knownTypes.Find(target) is { Kind: ManagedTypeKind.Reference } type && offset > 0 ? types.FindInstanceLeaves(type, offset, ReferenceSize) : null;
		return leaves is [LayoutLeaf { Type.Kind: ManagedTypeKind.Reference } leaf] && leaf.Offset == offset
			? (GetAddress(isStatic ? null : target, leaf.Path.AsSpan()), leaf.Type)
			: null;
	}

	/// <summary>
	/// The address of the first character of a string where a method wants that of a byte, or null for everything else.
	/// </summary>
	/// <remarks>
	/// The class library compares strings as bytes: <c>ref Unsafe.As&lt;char, byte&gt;(ref text.GetRawStringData())</c>. That is the same
	/// address. The field is private and has another type than the parameter, so no body can have such an argument. It is only there to
	/// recognize the code of <see cref="string"/> in a caller.
	/// </remarks>
	private Term? FindFirstCharacter(Term target, ManagedType type, int offset, ManagedType element)
	{
		return type.Definition is { Namespace.Value: "System", Name.Value: "String" }
			&& element.Definition is { Namespace.Value: "System", Name.Value: "Byte" }
			&& services.Layout.TryGet(RuntimeOffset.StringFirstCharacter, out int first) && offset == first
			&& types.FindInstanceLeaves(type, offset, 2) is [LayoutLeaf { Path: [ManagedField character] } leaf] && leaf.Offset == offset
				? terms.FieldAddress(target, character)
				: null;
	}

	/// <summary>
	/// The leaves in a range of bytes behind a by-reference, or null if the range is not inside the location. There are none in a range
	/// that only has padding.
	/// </summary>
	/// <param name="element">The type of the location.</param>
	/// <param name="offset">The offset from the start of the location.</param>
	/// <param name="size">The number of bytes.</param>
	/// <exception cref="StubException">The layout of the type is not known.</exception>
	public ImmutableArray<LayoutLeaf>? FindReferencedLeaves(ManagedType element, int offset, int size)
	{
		if (types.GetLeaves(element) is not { } leaves || types.GetSize(element) is not { } total)
		{
			throw new StubException(StubReason.UnknownTypeLayout, element.ToString());
		}
		return offset >= 0 && (long)offset + size <= total ? [.. leaves.Where(l => l.Offset < offset + size && offset < l.Offset + l.Size)] : null;
	}

	/// <summary>
	/// The address of the last of some fields, each of which is in the structure that the one before it holds.
	/// </summary>
	/// <param name="container">The object or the by-reference that has the first field, or null for a static field.</param>
	/// <param name="path">The fields. Without any, the by-reference is the address.</param>
	public Term GetAddress(Term? container, ReadOnlySpan<ManagedField> path)
	{
		Term? address = container;
		foreach (ManagedField field in path)
		{
			address = terms.FieldAddress(address, field);
		}
		return address ?? throw new StubException(StubReason.UnknownField, "no field");
	}

	private Term? Find(Term? container, ImmutableArray<LayoutLeaf>? leaves, ManagedType type, int offset, ManagedType element)
	{
		if (leaves is not { } found)
		{
			throw new StubException(StubReason.UnknownField, $"{type} offset 0x{offset:x}");
		}
		if (types.GetLeaves(element) is not [LayoutLeaf first, ..])
		{
			throw new StubException(StubReason.UnknownTypeLayout, element.ToString());
		}
		foreach (LayoutLeaf leaf in found.Where(l => l.Offset == offset + first.Offset))
		{
			for (int length = 1; length <= leaf.Path.Length; length++)
			{
				if (leaf.Path[length - 1].Type == element && leaf.Path.AsSpan()[length..].SequenceEqual(first.Path.AsSpan()))
				{
					return GetAddress(container, leaf.Path.AsSpan()[..length]);
				}
			}
		}
		return null;
	}

	private int GetSize(ManagedType element)
	{
		return types.GetSize(element) ?? throw new StubException(StubReason.UnknownTypeLayout, element.ToString());
	}

	private bool IsArray(Term value)
	{
		return knownTypes.Find(value) is { IsArray: true };
	}

	/// <summary>
	/// Whether a term is a reference or an offset from one.
	/// </summary>
	private static bool IsPointer(Term address)
	{
		return address.IsReference
			|| address is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.StaticFields } }
			|| (address.Kind is TermKind.Linear && address.Arguments.Any(IsPointer));
	}
}
