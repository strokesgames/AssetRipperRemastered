using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Turns the addresses of a method into stack slots, metadata, constants, fields and array elements.
/// </summary>
/// <remarks>
/// <para>
/// An address is a sum. One part of it says what it points into: the stack pointer, an object, or a structure of the runtime. The
/// rest must be a constant, which is the offset, or an array index. Whatever does not have this form is refused.
/// </para>
/// <para>
/// A metadata slot only holds its handle after the method has loaded it, so the slots that the guards of the method load are
/// remembered here.
/// </para>
/// </remarks>
internal sealed class ManagedMemory : INativeMemory
{
	private const int MaximumOffset = int.MaxValue / 2;
	private const int MaximumLeafSize = 8;

	/// <summary>
	/// The size of the header of every object, behind which the value in a box starts.
	/// </summary>
	public const int BoxHeaderSize = 16;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private readonly KnownTypes types;
	private readonly HashSet<ulong> loadedSlots = [];
	private readonly List<Term> storedReferences = [];
	private bool isEverythingLoaded;

	/// <summary>
	/// The addresses where the method has stored references, in order.
	/// </summary>
	public IReadOnlyList<Term> StoredReferences => storedReferences;

	public ManagedMemory(LifterServices services, TermFactory terms, EffectRecorder recorder)
	{
		this.services = services;
		this.terms = terms;
		this.recorder = recorder;
		types = new KnownTypes(services.Model, recorder);
	}

	/// <summary>
	/// Notes that the metadata slot at an address holds its handle from now on.
	/// </summary>
	/// <returns>The handle.</returns>
	/// <exception cref="StubException">There is no slot at the address.</exception>
	public Term MarkLoaded(Term address)
	{
		if (RuntimeValue.GetImageAddress(address) is not { } slotAddress || services.Slots.Find(slotAddress) is not { } slot)
		{
			throw new StubException(StubReason.UnresolvedMetadata, "unknown metadata slot");
		}
		loadedSlots.Add(slotAddress);
		return slot.ToTerm(terms);
	}

	/// <summary>
	/// Notes that all metadata slots the method uses hold their handles from now on.
	/// </summary>
	public void MarkEverythingLoaded()
	{
		isEverythingLoaded = true;
	}

	/// <summary>
	/// The addresses of the metadata slots that hold their handles.
	/// </summary>
	public IReadOnlySet<ulong> LoadedSlots => loadedSlots;

	/// <summary>
	/// Whether all metadata slots the method uses hold their handles.
	/// </summary>
	public bool IsEverythingLoaded => isEverythingLoaded;

	/// <summary>
	/// Starts with the metadata slots that an earlier block has loaded.
	/// </summary>
	public void RestoreLoaded(IEnumerable<ulong> slots, bool isEverything)
	{
		loadedSlots.UnionWith(slots);
		isEverythingLoaded = isEverything;
	}

	/// <summary>
	/// Whether a write barrier for an address makes sense: the method has stored a reference there, or it is on its own stack, where
	/// the generated code has barriers for the fields of structures too.
	/// </summary>
	public bool CanHaveBarrier(Term address)
	{
		return storedReferences.Contains(address) || NativeState.GetStackOffset(address) is not null;
	}

	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		if (NativeState.GetStackOffset(address) is { } stackOffset)
		{
			return state.Frame.Load(terms, stackOffset, width / 8);
		}
		if (RuntimeValue.GetImageAddress(address) is { } imageAddress)
		{
			return LoadGlobal(origin, imageAddress, width);
		}
		if (FindArray(address) is { } array)
		{
			return LoadFromArray(array, terms.Subtract(address, array), width);
		}
		if (ClassStructures.TryLoadAncestor(terms, address, width) is { } ancestor)
		{
			return ancestor;
		}
		(Term target, int offset) = Split(address);
		if (ClassStructures.TryLoad(services.Layout, terms, target, offset, width) is { } part)
		{
			return part;
		}
		if (target.Kind is TermKind.TypeHandle)
		{
			return LoadClass((ManagedType)target.Tag!, offset, width);
		}
		if (width == 64 && IsObject(target) && services.Layout.TryGet(RuntimeOffset.ObjectClass, out int classOffset) && offset == classOffset)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.ObjectClass, target), 64);
		}
		if (target is { Kind: TermKind.Runtime, Tag: RuntimeValue value } && FindDispatchValue(value, offset, width) is { } found)
		{
			return terms.Runtime(found, width);
		}
		return LoadLeaves(FindLeaves(target, offset, width / 8), offset, width / 8);
	}

	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		if (NativeState.GetStackOffset(address) is { } stackOffset)
		{
			state.Frame.Store(stackOffset, value);
			return;
		}
		if (RuntimeValue.GetImageAddress(address) is not null)
		{
			throw new StubException(StubReason.UntypedMemory, "store to a global variable");
		}
		if (FindArray(address) is { } array)
		{
			(Term element, int elementOffset) = ElementAccess.Find(services, terms, recorder, array, GetElementType(array), terms.Subtract(address, array));
			StoreLeaves(origin, address, FindElementLeaves(element, elementOffset, value.Width / 8), elementOffset, value);
			return;
		}
		(Term target, int offset) = Split(address);
		StoreLeaves(origin, address, FindLeaves(target, offset, value.Width / 8), offset, value);
	}

	/// <summary>
	/// The array that an address points into, or null.
	/// </summary>
	private Term? FindArray(Term address)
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

	private bool IsArray(Term value)
	{
		return types.Find(value) is { IsArray: true };
	}

	private ManagedType GetElementType(Term array)
	{
		return types.Find(array)!.ElementType!;
	}

	/// <summary>
	/// Reads the class, the length or an element of an array.
	/// </summary>
	private Term LoadFromArray(Term array, Term distance, int width)
	{
		if (distance.IsConstant)
		{
			if (width == 64 && services.Layout.TryGet(RuntimeOffset.ObjectClass, out int classOffset) && distance.Value == (UInt128)classOffset)
			{
				return terms.Runtime(new RuntimeValue(RuntimeValueKind.ObjectClass, array), 64);
			}
			if (width is 32 or 64 && services.Layout.TryGet(RuntimeOffset.ArrayLength, out int lengthOffset) && distance.Value == (UInt128)lengthOffset)
			{
				return terms.ZeroExtend(terms.ArrayLength(array), width);
			}
		}
		(Term element, int offset) = ElementAccess.Find(services, terms, recorder, array, GetElementType(array), distance);
		return LoadLeaves(FindElementLeaves(element, offset, width / 8), offset, width / 8);
	}

	/// <summary>
	/// The leaves in a range of bytes of an array element, by offset.
	/// </summary>
	private (Term? Container, ImmutableArray<LayoutLeaf> Leaves) FindElementLeaves(Term element, int offset, int size)
	{
		ManagedType type = (ManagedType)element.Tag!;
		if (offset + size > services.Types.GetSize(type))
		{
			throw new StubException(StubReason.ArrayAccess, "several elements at once");
		}
		ImmutableArray<LayoutLeaf>? leaves = services.Types.GetLeaves(type);
		return (element, Order(leaves?.RemoveAll(l => l.Offset + l.Size <= offset || l.Offset >= offset + size), type, offset));
	}

	/// <summary>
	/// Copies bytes, as the C function <c>memcpy</c> does.
	/// </summary>
	public void Copy(NativeState state, ulong origin, Term target, Term source, int size)
	{
		// Everything is read first, because the order in which the function does it is not known.
		List<(int Offset, Term Value)> parts = [];
		int step;
		for (int offset = 0; offset < size; offset += step)
		{
			step = int.Min(GetStep(target, offset, size), GetStep(source, offset, size));
			parts.Add((offset, Load(state, origin, terms.Add(source, terms.SignedConstant(offset, 64)), step * 8)));
		}
		foreach ((int offset, Term value) in parts)
		{
			Store(state, origin, terms.Add(target, terms.SignedConstant(offset, 64)), value);
		}
	}

	/// <summary>
	/// Sets each of some bytes to the same value, as the C function <c>memset</c> does.
	/// </summary>
	public void Fill(NativeState state, ulong origin, Term target, Term value, int size)
	{
		int step;
		for (int offset = 0; offset < size; offset += step)
		{
			step = GetStep(target, offset, size);
			Store(state, origin, terms.Add(target, terms.SignedConstant(offset, 64)), terms.Concat([.. Enumerable.Repeat(value, step)]));
		}
	}

	/// <summary>
	/// The number of bytes at an address that can be accessed at once without cutting a value in two. Every value is at a multiple of
	/// its size, counted from the start of the object, and none has more than eight bytes.
	/// </summary>
	private int GetStep(Term address, int offset, int size)
	{
		// The size of an array element is a multiple of the largest value in it, so the index makes no difference.
		int start = (NativeState.GetStackOffset(address) ?? (FindArray(address) is null ? Split(address).Offset : (int)(address.Value % (UInt128)MaximumLeafSize))) + offset;
		int step = MaximumLeafSize;
		while (start % step != 0 || step > size - offset)
		{
			step /= 2;
		}
		return step;
	}

	/// <summary>
	/// Divides an address into what it points into and the offset.
	/// </summary>
	private static (Term Target, int Offset) Split(Term address)
	{
		if (address.Kind is not TermKind.Linear)
		{
			return (address, 0);
		}
		Term? target = null;
		bool isIndexed = false;
		for (int i = 0; i < address.Arguments.Length; i++)
		{
			Term argument = address.Arguments[i];
			bool isPointer = argument.IsReference || argument.Contains(TermContents.StackAddress | TermContents.RuntimeValue);
			if (address.Factors[i] == UInt128.One && target is null && (isPointer || address.Arguments.Length == 1))
			{
				target = argument;
			}
			else
			{
				isIndexed = true;
			}
		}
		if (target is null)
		{
			throw new StubException(StubReason.UntypedMemory, "computed address");
		}
		if (isIndexed)
		{
			throw target.Contains(TermContents.StackAddress)
				? new StubException(StubReason.StackAddressEscapes, "indexed stack access")
				: new StubException(target.Type is { ElementType: not null } ? StubReason.ArrayAccess : StubReason.UntypedMemory, "indexed access");
		}
		Int128 offset = TermFactory.ToSigned(address.Value, 64);
		return offset >= -MaximumOffset && offset <= MaximumOffset ? (target, (int)offset) : throw new StubException(StubReason.UntypedMemory, "huge offset");
	}

	private Term LoadGlobal(ulong origin, ulong address, int width)
	{
		if (services.Slots.Find(address) is { } slot)
		{
			return width == 64 && (isEverythingLoaded || loadedSlots.Contains(address))
				? slot.ToTerm(terms)
				: terms.Runtime(new RuntimeValue(RuntimeValueKind.UnloadedSlot, null, origin), width);
		}
		int size = width / 8;
		byte[] bytes = new byte[size];
		if (services.Image.IsReadOnly(address, size) && services.Image.TryRead(address, bytes))
		{
			UInt128 value = UInt128.Zero;
			for (int i = size - 1; i >= 0; i--)
			{
				value = (value << 8) | bytes[i];
			}
			return terms.Constant(value, width);
		}
		return terms.Runtime(new RuntimeValue(RuntimeValueKind.GlobalVariable, address, origin), width);
	}

	/// <summary>
	/// What generated code reads from the class of an object, or from an entry of a virtual table, to find a method. Null for
	/// everything else.
	/// </summary>
	/// <remarks>
	/// The class of an object never changes, and neither does its table, so the value does not depend on when it is read.
	/// </remarks>
	private RuntimeValue? FindDispatchValue(RuntimeValue target, int offset, int width)
	{
		if (!services.Layout.TryGet(RuntimeOffset.ClassVirtualTable, out int table) || !services.Layout.TryGet(RuntimeOffset.VirtualEntrySize, out int size))
		{
			return null;
		}
		return (target.Kind, width) switch
		{
			(RuntimeValueKind.InterfaceEntry, 64) when offset >= 0 && offset < size => FindEntryPart(target.Subject, target.Origin, offset),
			(RuntimeValueKind.ObjectClass, 64) when offset >= table => FindEntryPart(target.Subject, (ulong)((offset - table) / size), (offset - table) % size),
			(RuntimeValueKind.ObjectClass, 64) when services.Layout.TryGet(RuntimeOffset.ClassInterfaceOffsets, out int list) && offset == list
				=> new RuntimeValue(RuntimeValueKind.InterfaceList, target.Subject),
			(RuntimeValueKind.ObjectClass, 16) when offset >= 0 && offset < table => new RuntimeValue(RuntimeValueKind.ClassNumber, target.Subject, (ulong)offset),
			_ => null,
		};
	}

	private RuntimeValue? FindEntryPart(object? subject, ulong number, int offset)
	{
		return services.Layout.TryGet(RuntimeOffset.VirtualEntryPointer, out int pointer) && offset == pointer ? new RuntimeValue(RuntimeValueKind.VirtualMethodPointer, subject, number)
			: services.Layout.TryGet(RuntimeOffset.VirtualEntryMethod, out int method) && offset == method ? new RuntimeValue(RuntimeValueKind.VirtualMethodInfo, subject, number)
			: null;
	}

	private Term LoadClass(ManagedType type, int offset, int width)
	{
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.ClassStaticFields, out int staticFields) && offset == staticFields)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.StaticFields, type), 64);
		}
		if (width == 32 && services.Layout.TryGet(RuntimeOffset.ClassConstructorFinished, out int constructorFinished) && offset == constructorFinished)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.ConstructorFinished, type), 32);
		}
		throw new StubException(StubReason.RuntimeLayout, $"class offset 0x{offset:x}");
	}

	private Term LoadLeaves((Term? Container, ImmutableArray<LayoutLeaf> Leaves) found, int offset, int size)
	{
		(Term? container, ImmutableArray<LayoutLeaf> leaves) = found;
		// The parts from the most significant to the least, with undefined padding between them.
		List<Term> parts = [];
		int end = offset + size;
		foreach (LayoutLeaf leaf in leaves.Reverse())
		{
			int from = int.Max(leaf.Offset, offset);
			int to = int.Min(leaf.Offset + leaf.Size, end);
			AddPadding(parts, end - to);
			if (to - from != leaf.Size && leaf.Type.IsReference)
			{
				throw new StubException(StubReason.UnknownField, "part of a reference");
			}
			Term value = recorder.Load(GetAddress(container, leaf), leaf.Type);
			parts.Add(terms.Extract(value, (from - leaf.Offset) * 8, (to - from) * 8));
			end = from;
		}
		AddPadding(parts, end - offset);
		return terms.Concat([.. parts]);
	}

	private void AddPadding(List<Term> parts, int size)
	{
		if (size > 0)
		{
			parts.Add(terms.Undefined(size * 8));
		}
	}

	private void StoreLeaves(ulong origin, Term address, (Term? Container, ImmutableArray<LayoutLeaf> Leaves) found, int offset, Term value)
	{
		int size = value.Width / 8;
		(Term? container, ImmutableArray<LayoutLeaf> leaves) = found;
		if (leaves.Any(l => l.Offset < offset || l.Offset + l.Size > offset + size))
		{
			throw new StubException(StubReason.PartialFieldStore);
		}
		foreach (LayoutLeaf leaf in leaves)
		{
			Term part = terms.Extract(value, (leaf.Offset - offset) * 8, leaf.Type.Width);
			ValueRules.Check(part, leaf.Type);
			recorder.Store((long)origin, GetAddress(container, leaf), leaf.Type, part);
			if (leaf.Type.Kind is ManagedTypeKind.Reference)
			{
				storedReferences.Add(terms.Add(address, terms.SignedConstant(leaf.Offset - offset, 64)));
			}
		}
	}

	/// <summary>
	/// The leaves in a range of bytes of an object or of the static fields of a class, by offset, and the object, which is null for
	/// static fields.
	/// </summary>
	private (Term? Container, ImmutableArray<LayoutLeaf> Leaves) FindLeaves(Term target, int offset, int size)
	{
		if (target is { Kind: TermKind.Runtime, Tag: RuntimeValue value })
		{
			if (value is { Kind: RuntimeValueKind.StaticFields, Subject: ManagedType owner })
			{
				return (null, Order(services.Types.FindStaticLeaves(owner, offset, size), owner, offset));
			}
			if (value.Kind is RuntimeValueKind.ObjectClass)
			{
				bool isInTable = services.Layout.TryGet(RuntimeOffset.ClassVirtualTable, out int table) && offset >= table;
				throw new StubException(isInTable ? StubReason.VirtualCall : StubReason.TypeTest);
			}
			throw value.ToException();
		}
		if (target.Contains(TermContents.Inexpressible))
		{
			ValueRules.CheckExpressible(target);
		}
		if (offset >= BoxHeaderSize && types.FindBoxed(target) is { } boxed)
		{
			ImmutableArray<LayoutLeaf>? values = services.Types.GetLeaves(boxed);
			int start = offset - BoxHeaderSize;
			ImmutableArray<LayoutLeaf>? read = values?.RemoveAll(l => l.Offset + l.Size <= start || l.Offset >= start + size);
			return (terms.BoxedValueAddress(target, boxed), Order(read is { } found ? [.. found.Select(l => l with { Offset = l.Offset + BoxHeaderSize })] : null, boxed, offset));
		}
		if (types.Find(target) is not { } type)
		{
			throw new StubException(StubReason.UntypedMemory, target.Kind.ToString());
		}
		if (type.Kind is not ManagedTypeKind.Reference)
		{
			ValueRules.CheckSupported(type);
			throw new StubException(StubReason.UntypedMemory, "number as an address");
		}
		if (type.ElementType is not null)
		{
			throw new StubException(StubReason.ArrayAccess);
		}
		return (target, Order(services.Types.FindInstanceLeaves(type, offset, size), type, offset));
	}

	private static ImmutableArray<LayoutLeaf> Order(ImmutableArray<LayoutLeaf>? leaves, ManagedType type, int offset)
	{
		if (leaves is not { } found)
		{
			throw new StubException(StubReason.UnknownField, $"{type} offset 0x{offset:x}");
		}
		ImmutableArray<LayoutLeaf> ordered = [.. found.OrderBy(l => l.Offset)];
		for (int i = 1; i < ordered.Length; i++)
		{
			if (ordered[i].Offset < ordered[i - 1].Offset + ordered[i - 1].Size)
			{
				throw new StubException(StubReason.UnknownTypeLayout, "overlapping fields");
			}
		}
		return ordered;
	}

	private Term GetAddress(Term? container, LayoutLeaf leaf)
	{
		Term? address = container;
		foreach (ManagedField field in leaf.Path)
		{
			address = terms.FieldAddress(address, field);
		}
		return address ?? throw new StubException(StubReason.UnknownField, "no field");
	}

	/// <summary>
	/// Whether a value is an object, so that the first thing in its memory is its class.
	/// </summary>
	private bool IsObject(Term value)
	{
		return types.Find(value) is { Kind: ManagedTypeKind.Reference };
	}
}
