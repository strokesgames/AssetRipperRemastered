using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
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
	/// How many of the last stored fields are remembered for the next block.
	/// </summary>
	private const int MaximumStoredFields = 16;

	/// <summary>
	/// The size of the header of every object, behind which the value in a box starts.
	/// </summary>
	public const int BoxHeaderSize = 16;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly EffectRecorder recorder;
	private readonly KnownTypes types;
	private readonly FrameVariables variables;
	private readonly ImmutableArray<WriteBarrierCode> writeBarriers;
	private readonly HashSet<ulong> loadedSlots = [];
	private readonly List<Term> storedReferences = [];

	/// <summary>
	/// The addresses where the method has stored references, in order.
	/// </summary>
	public IReadOnlyList<Term> StoredReferences => storedReferences;

	/// <summary>
	/// Finds the locations that addresses mean.
	/// </summary>
	public AddressResolver Addresses { get; }

	/// <summary>
	/// Turns structures into bytes and back.
	/// </summary>
	public StructureValues Structures { get; }

	/// <summary>
	/// Prepares a block.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="recorder">The effects of the block.</param>
	/// <param name="variables">The variables of the method.</param>
	/// <param name="writeBarriers">The write barriers of which the method may contain copies.</param>
	public ManagedMemory(LifterServices services, TermFactory terms, EffectRecorder recorder, FrameVariables variables, ImmutableArray<WriteBarrierCode> writeBarriers)
	{
		this.writeBarriers = writeBarriers;
		this.services = services;
		this.terms = terms;
		this.recorder = recorder;
		this.variables = variables;
		types = new KnownTypes(services.Model, recorder);
		Addresses = new AddressResolver(services, terms, recorder, types);
		Structures = new StructureValues(terms, services.Types);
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
	/// Notes that the metadata slots in a list hold their handles from now on.
	/// </summary>
	/// <param name="number">The number of the list, which generated code passes as a constant with 32 bits.</param>
	/// <exception cref="StubException">There is no such list.</exception>
	public void MarkListLoaded(Term number)
	{
		Term low = terms.Truncate(number, 32);
		if (!low.IsConstant || services.Slots.FindList((uint)low.Value) is not { } slots)
		{
			throw new StubException(StubReason.UnresolvedMetadata, "unknown list of metadata slots");
		}
		loadedSlots.UnionWith(slots);
	}

	/// <summary>
	/// The addresses of the metadata slots that hold their handles.
	/// </summary>
	public IReadOnlySet<ulong> LoadedSlots => loadedSlots;

	/// <summary>
	/// Starts with the metadata slots that an earlier block has loaded.
	/// </summary>
	public void RestoreLoaded(IEnumerable<ulong> slots)
	{
		loadedSlots.UnionWith(slots);
	}

	/// <summary>
	/// The last fields of arguments among the <see cref="StoredReferences"/>. They mean the same in every block.
	/// </summary>
	public ImmutableArray<Term> StoredFields => [.. storedReferences.Where(IsFieldOfArgument).Distinct().TakeLast(MaximumStoredFields)];

	/// <summary>
	/// Starts with the references that an earlier block has stored.
	/// </summary>
	public void RestoreStored(IEnumerable<Term> references)
	{
		storedReferences.AddRange(references);
	}

	private static bool IsFieldOfArgument(Term address)
	{
		return address.Kind is TermKind.Linear && address.Arguments.All(a => a.Kind is TermKind.Argument);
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
			return ReadStack(state, stackOffset, width / 8);
		}
		if (RuntimeValue.GetImageAddress(address) is { } imageAddress)
		{
			return LoadGlobal(origin, imageAddress, width);
		}
		if (Addresses.FindArray(address) is { } array)
		{
			return LoadFromArray(array, terms.Subtract(address, array), width);
		}
		if (WriteBarrierMarks.IsInTable(address) && services.Image.IsReadOnly((ulong)address.Value, 1))
		{
			// Whether the entry itself is there and never changes is checked by whoever knows the number.
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.TableEntry, address), width);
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
		if (target.Kind is TermKind.MethodHandle)
		{
			return LoadMethod((ManagedMethod)target.Tag!, offset, width);
		}
		if (target is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.GenericContext, Subject: { } owner } })
		{
			return LoadGenericContext(owner, offset, width);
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
			StoreStack(state, origin, stackOffset, value);
			return;
		}
		if (RuntimeValue.GetImageAddress(address) is not null)
		{
			throw new StubException(StubReason.UntypedMemory, "store to a global variable");
		}
		if (Addresses.FindArray(address) is { } array)
		{
			(Term element, int elementOffset) = ElementAccess.Find(services, terms, recorder, array, Addresses.GetElementType(array), terms.Subtract(address, array));
			StoreLeaves(origin, address, FindElementLeaves(element, elementOffset, value.Width / 8), elementOffset, value);
			return;
		}
		(Term target, int offset) = Split(address);
		StoreLeaves(origin, address, FindLeaves(target, offset, value.Width / 8), offset, value);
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
		(Term element, int offset) = ElementAccess.Find(services, terms, recorder, array, Addresses.GetElementType(array), distance);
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
		int start = (NativeState.GetStackOffset(address) ?? (Addresses.FindArray(address) is null ? Split(address).Offset : (int)(address.Value % (UInt128)MaximumLeafSize))) + offset;
		int step = MaximumLeafSize;
		while (start % step != 0 || step > size - offset)
		{
			step /= 2;
		}
		return step;
	}

	/// <summary>
	/// The address of a place on the stack for a by-reference argument. The place belongs to a variable from now on.
	/// </summary>
	/// <remarks>
	/// What is there already is stored to the variable, unless the called method gives it a value before it can use it. Then the source
	/// does not need one either, and the zeros that IL2CPP puts there say nothing.
	/// </remarks>
	/// <param name="state">The state before the call.</param>
	/// <param name="origin">The address of the call.</param>
	/// <param name="offset">The offset of the place from the stack pointer on entry.</param>
	/// <param name="type">The type of the location that the called method expects.</param>
	/// <param name="isAssigned">Whether the called method certainly gives it a value first.</param>
	/// <exception cref="StubException">The called method may read something that nothing has written.</exception>
	public Term GetVariableAddress(NativeState state, ulong origin, int offset, ManagedType type, bool isAssigned)
	{
		int size = Structures.GetSize(type);
		if (FindAddress(state, offset, type) is { } inner)
		{
			return inner;
		}
		while (state.Frame.FindVariable(offset, size) is { } other)
		{
			Release(state, other);
		}
		ImmutableArray<LayoutLeaf> leaves = Structures.GetLeaves(type);
		ImmutableArray<Term> values = isAssigned ? [] : ReadLeaves(state, offset, leaves);
		if (values.Any(v => v.Contains(TermContents.Undefined)))
		{
			throw new StubException(StubReason.UndefinedValue, $"{type} variable without a value {string.Join(", ", values)}");
		}
		StackVariable variable = new(offset, size, type);
		state.Frame.AddVariable(variable);
		Term address = variables.GetAddress(variable);
		for (int i = 0; i < values.Length; i++)
		{
			StoreStack(state, origin, offset + leaves[i].Offset, values[i]);
		}
		return address;
	}

	/// <summary>
	/// Compares what is in the places on the stack with types, as they are now.
	/// </summary>
	/// <remarks>
	/// Thousands of methods can share their code, and each has a type of its own. So nothing is read twice, and nothing here throws for a
	/// type that is not understood.
	/// </remarks>
	public FitPlace CreateFit(NativeState state)
	{
		Dictionary<(int Offset, int Size), Term?> values = [];
		return Fit;

		PlaceFit Fit(Term place, ManagedType type)
		{
			if (NativeState.GetStackOffset(place) is not { } offset || services.Types.GetLeaves(type) is not { } leaves)
			{
				return PlaceFit.None;
			}
			PlaceFit result = PlaceFit.SameType;
			foreach (LayoutLeaf leaf in leaves)
			{
				if (Read(offset + leaf.Offset, leaf.Size) is not { } value || (!value.IsZero && value.IsReference != leaf.Type.Kind is ManagedTypeKind.Reference))
				{
					return PlaceFit.None;
				}
				if (ValueTypes.Find(services.Model, value) is { } own && own != leaf.Type)
				{
					result = PlaceFit.Possible;
				}
			}
			return result;
		}

		Term? Read(int offset, int size)
		{
			if (!values.TryGetValue((offset, size), out Term? value))
			{
				try
				{
					value = ReadStack(state, offset, size);
				}
				catch (StubException exception) when (!StubReasons.IsLimit(exception.Reason))
				{
					// The place belongs to the caller.
				}
				value = value is null || value.Contains(TermContents.Undefined) ? null : value;
				values.Add((offset, size), value);
			}
			return value;
		}
	}

	/// <summary>
	/// Ends the use of a place on the stack by a variable. What the variable holds is an ordinary value there from now on.
	/// </summary>
	/// <exception cref="StubException">Something may still lead to the variable.</exception>
	public void Release(NativeState state, StackVariable variable)
	{
		ImmutableArray<LayoutLeaf> leaves = Structures.GetLeaves(variable.Type);
		ImmutableArray<Term> values = ReadLeaves(state, variable.Offset, leaves);
		state.Frame.RemoveVariable(variable);
		for (int i = 0; i < values.Length; i++)
		{
			state.Frame.Store(variable.Offset + leaves[i].Offset, values[i]);
		}
	}

	/// <summary>
	/// Uses a place on the stack for something else, in code whose effects do not count. A variable there is not needed any more.
	/// </summary>
	public void Overwrite(NativeState state, int offset, Term value)
	{
		while (state.Frame.FindVariable(offset, value.Width / 8) is { } variable)
		{
			Release(state, variable);
		}
		state.Frame.Store(offset, value);
	}

	/// <summary>
	/// Forgets a range of the stack. A variable that has a part of it is no variable any more.
	/// </summary>
	public void Forget(NativeState state, int offset, int size)
	{
		while (state.Frame.FindVariable(offset, size) is { } variable)
		{
			state.Frame.RemoveVariable(variable);
		}
		state.Frame.Forget(offset, size);
	}

	/// <summary>
	/// Reads a structure from the stack.
	/// </summary>
	public Term ReadStructure(NativeState state, int offset, ManagedType type)
	{
		return terms.Aggregate(type, ReadLeaves(state, offset, Structures.GetLeaves(type)));
	}

	/// <summary>
	/// Reads the parts of a value from the stack.
	/// </summary>
	public ImmutableArray<Term> ReadLeaves(NativeState state, int offset, ImmutableArray<LayoutLeaf> leaves)
	{
		return [.. leaves.Select(l => ReadStack(state, offset + l.Offset, l.Size))];
	}

	/// <summary>
	/// Writes a structure to the stack, which can be a new value of a variable or of a structure in it.
	/// </summary>
	public void WriteStructure(NativeState state, ulong origin, int offset, Term structure, ManagedType type)
	{
		if (FindAddress(state, offset, type) is { } address)
		{
			ImmutableArray<LayoutLeaf> leaves = Structures.GetLeaves(type);
			for (int i = 0; i < leaves.Length; i++)
			{
				recorder.Store((long)origin, Addresses.GetAddress(address, leaves[i].Path.AsSpan()), leaves[i].Type, terms.Member(structure, i, leaves[i].Type));
			}
			return;
		}
		int size = Structures.GetSize(type);
		while (state.Frame.FindVariable(offset, size) is { } variable)
		{
			Release(state, variable);
		}
		Structures.Write(state.Frame, offset, structure, type);
	}

	/// <summary>
	/// Checks that a place on the stack still belongs to the variable that an address leads to.
	/// </summary>
	/// <param name="state">The state before the call to which both are passed.</param>
	/// <param name="place">The address of the place.</param>
	/// <param name="address">The address in the variable.</param>
	public void CheckVariable(NativeState state, Term place, Term address)
	{
		while (address.Kind is TermKind.FieldAddress)
		{
			address = address.Arguments[0];
		}
		if (NativeState.GetStackOffset(place) is not { } offset || state.Frame.FindVariable(offset, 1) is not { } variable || variables.GetAddress(variable) != address)
		{
			throw new StubException(StubReason.StackAddressEscapes, "two variables in one place");
		}
	}

	/// <summary>
	/// The address of a place in a variable, or null if the place does not belong to one or does not have a part with the type.
	/// </summary>
	private Term? FindAddress(NativeState state, int offset, ManagedType type)
	{
		return state.Frame.FindVariable(offset, 1) is { } variable && offset + Structures.GetSize(type) <= variable.Offset + variable.Size && offset >= variable.Offset
			? Addresses.Find(terms.Add(variables.GetAddress(variable), terms.SignedConstant(offset - variable.Offset, 64)), type)
			: null;
	}

	/// <summary>
	/// Reads from the stack, where a part can belong to variables.
	/// </summary>
	public Term ReadStack(NativeState state, int offset, int size)
	{
		// The parts from the least significant to the most.
		List<Term> parts = [];
		int end = offset + size;
		while (offset < end)
		{
			StackVariable? variable = FindPiece(state, offset, end, out int next);
			parts.Add(variable is null ? state.Frame.Load(terms, offset, next - offset) : LoadLeaves(FindLeaves(variables.GetAddress(variable), offset - variable.Offset, next - offset), offset - variable.Offset, next - offset));
			offset = next;
		}
		parts.Reverse();
		return terms.Concat([.. parts]);
	}

	/// <summary>
	/// Writes to the stack, where a part can belong to variables.
	/// </summary>
	private void StoreStack(NativeState state, ulong origin, int offset, Term value)
	{
		int start = offset;
		int end = offset + value.Width / 8;
		while (offset < end)
		{
			StackVariable? variable = FindPiece(state, offset, end, out int next);
			Term part = terms.Extract(value, (offset - start) * 8, (next - offset) * 8);
			if (variable is not null && !IsValueOf(variable, offset - variable.Offset, part))
			{
				// The compiler uses the place for something else, because the variable is not needed any more.
				Release(state, variable);
				variable = null;
			}
			if (variable is null)
			{
				state.Frame.Store(offset, part);
			}
			else
			{
				StoreLeaves(origin, terms.Add(terms.StackPointer(), terms.SignedConstant(offset, 64)), FindLeaves(variables.GetAddress(variable), offset - variable.Offset, next - offset), offset - variable.Offset, part);
			}
			offset = next;
		}
	}

	/// <summary>
	/// Whether something that is stored in the place of a variable can be a new value of the variable or of its fields.
	/// </summary>
	private bool IsValueOf(StackVariable variable, int offset, Term value)
	{
		int size = value.Width / 8;
		foreach (LayoutLeaf leaf in Addresses.FindReferencedLeaves(variable.Type, offset, size)!.Value)
		{
			if (leaf.Offset < offset || leaf.Offset + leaf.Size > offset + size)
			{
				return false;
			}
			Term part = terms.Extract(value, (leaf.Offset - offset) * 8, leaf.Type.Width);
			bool isReference = leaf.Type.Kind is ManagedTypeKind.Reference;
			bool isKnown = !part.Contains(TermContents.Inexpressible) && (isReference ? part.IsReference || part.IsZero : !part.IsReference);
			if (!isKnown || (isReference && StaticTypes.Find(services.Model, part) is { } type && !services.Model.IsAssignable(type, leaf.Type)))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The variable at the start of a range on the stack, or null if there is none, and the end of the part that belongs to it.
	/// </summary>
	private static StackVariable? FindPiece(NativeState state, int offset, int end, out int next)
	{
		StackVariable? variable = state.Frame.FindVariable(offset, end - offset);
		next = variable is null ? end : int.Min(end, variable.Offset > offset ? variable.Offset : variable.Offset + variable.Size);
		return variable is null || variable.Offset > offset ? null : variable;
	}

	/// <summary>
	/// Divides an address into what it points into and the offset.
	/// </summary>
	/// <exception cref="StubException">The offset is not constant.</exception>
	public static (Term Target, int Offset) Split(Term address)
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
			return width == 64 && loadedSlots.Contains(address)
				? slot.ToTerm(terms)
				: terms.Runtime(new RuntimeValue(RuntimeValueKind.UnloadedSlot, null, origin), width);
		}
		if (width == 64 && services.Defaults?.Find(address) is { } known)
		{
			return terms.TypeHandle(known);
		}
		if (width == 64 && services.Image.TryReadPointer(address, out ulong target))
		{
			return RuntimeValue.CreateImageAddress(terms, target);
		}
		if (services.ReadConstant(terms, address, width) is { } constant)
		{
			return constant;
		}
		return terms.Runtime(writeBarriers.Any(b => b.Flag == address && width == WriteBarrierCode.FlagWidth)
			? new RuntimeValue(RuntimeValueKind.BarrierNeeded, address)
			: new RuntimeValue(RuntimeValueKind.GlobalVariable, address, origin), width);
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
		if (target.Kind is RuntimeValueKind.GenericVirtualMethodInfo)
		{
			return width == 64 && GenericVirtualMethod.FindPointer(services.Layout) == offset ? target with { Kind = RuntimeValueKind.GenericVirtualMethodPointer } : null;
		}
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
		if (width < 64 && services.Layout.TryGet(RuntimeOffset.ClassHasConstructor, out int hasConstructor) && offset * 8L <= hasConstructor && hasConstructor < (offset * 8L) + width)
		{
			// Only one bit is known, but it is known for each class.
			List<Term> parts = [terms.Constant(type.HasStaticConstructor ? UInt128.One : UInt128.Zero, 1)];
			int bit = hasConstructor % 8;
			if (bit > 0)
			{
				parts.Add(terms.Undefined(bit));
			}
			if (bit < 7)
			{
				parts.Insert(0, terms.Undefined(7 - bit));
			}
			// Clang also reads the byte together with its neighbors.
			for (int i = hasConstructor / 8 - 1; i >= offset; i--)
			{
				parts.Add(CreateFlags(i));
			}
			for (int i = hasConstructor / 8 + 1; i < offset + (width / 8); i++)
			{
				parts.Insert(0, CreateFlags(i));
			}
			return terms.Concat([.. parts]);
		}
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.ClassRuntimeGenericContext, out int genericContext) && offset == genericContext)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.GenericContext, type), 64);
		}
		if (width == 8 && offset >= 0)
		{
			return CreateFlags(offset);
		}
		// Structures have no derived types, so their handle is the class of an object on the stack as well.
		if (type.IsValueType && FindDispatchValue(new RuntimeValue(RuntimeValueKind.ObjectClass, terms.TypeHandle(type)), offset, width) is { Kind: RuntimeValueKind.InterfaceList or RuntimeValueKind.ClassNumber } listed)
		{
			return terms.Runtime(listed, width);
		}
		throw new StubException(StubReason.RuntimeLayout, $"class offset 0x{offset:x}");

		// Only a guard may use it, whose work says what the flag stands for.
		Term CreateFlags(int position)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.ClassFlag, type, (ulong)position), 8);
		}
	}

	private Term LoadMethod(ManagedMethod method, int offset, int width)
	{
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.MethodVirtualPointer, out int virtualPointer) && offset == virtualPointer)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodVirtualPointer, method), 64);
		}
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.MethodPointer, out int pointer) && offset == pointer)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.MethodPointer, method), 64);
		}
		if (width == 16 && services.Layout.TryGet(RuntimeOffset.MethodSlot, out int methodSlot) && offset == methodSlot && services.Methods.FindSlot(method) is { } slot)
		{
			return terms.Constant((UInt128)slot, 16);
		}
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.MethodClass, out int methodClass) && offset == methodClass)
		{
			return terms.TypeHandle(method.Owner);
		}
		if (width == 64 && services.Layout.TryGet(RuntimeOffset.MethodRuntimeGenericContext, out int genericContext) && offset == genericContext)
		{
			return terms.Runtime(new RuntimeValue(RuntimeValueKind.GenericContext, method), 64);
		}
		throw new StubException(StubReason.RuntimeLayout, $"method offset 0x{offset:x}");
	}

	/// <summary>
	/// What an entry of the runtime generic context of a type or method stands for.
	/// </summary>
	private Term LoadGenericContext(object owner, int offset, int width)
	{
		if (width != 64 || offset % 8 != 0)
		{
			throw new StubException(StubReason.RuntimeLayout, $"generic context offset 0x{offset:x}");
		}
		MetadataSlot? entry = owner is ManagedMethod method ? services.Contexts.Find(method, offset / 8) : services.Contexts.Find((ManagedType)owner, offset / 8);
		return entry?.ToTerm(terms) ?? terms.Runtime(new RuntimeValue(RuntimeValueKind.ConstrainedMethodInfo, owner, (ulong)offset), 64);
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
			Term value = recorder.Load(Addresses.GetAddress(container, leaf.Path.AsSpan()), leaf.Type);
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
			recorder.Store((long)origin, Addresses.GetAddress(container, leaf.Path.AsSpan()), leaf.Type, part);
			if (leaf.Type.Kind is ManagedTypeKind.Reference)
			{
				storedReferences.Add(terms.Add(address, terms.SignedConstant(leaf.Offset - offset, 64)));
			}
		}
	}

	/// <summary>
	/// The leaves in a range of bytes of an object, of the location behind a by-reference or of the static fields of a class, by offset,
	/// and the object or by-reference, which is null for static fields.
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
		if (type is { Kind: ManagedTypeKind.ByReference, ElementType: { } element })
		{
			// IL2CPP does not check such an address for null, and neither does IL.
			return (target, Order(Addresses.FindReferencedLeaves(element, offset, size), type, offset));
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

	/// <summary>
	/// Whether a value is an object, so that the first thing in its memory is its class.
	/// </summary>
	private bool IsObject(Term value)
	{
		return types.Find(value) is { Kind: ManagedTypeKind.Reference };
	}
}
