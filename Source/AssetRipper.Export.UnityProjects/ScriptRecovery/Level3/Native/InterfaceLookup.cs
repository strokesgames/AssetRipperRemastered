using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The search for the methods of an interface in the virtual table of an object.
/// </summary>
/// <remarks>
/// <para>
/// Generated code goes through the list of interfaces in the class of the object. If it finds the interface, the element says where the
/// methods of the interface start in the table. Otherwise it calls a function of the runtime with the object, the interface and the
/// number of the method, which finds the same thing in another way or throws an exception. The loop is not in the source, so all of this
/// has to become one value: the entry of the table.
/// </para>
/// <para>
/// The loop itself does not have to be understood. An element that was compared with the interface and is equal to it gives the right
/// answer, whichever one it is, so everything that the loop changes is treated as unknown. What is checked is that the code changes
/// nothing but registers, that an entry is only taken from an element that was just found to be the right one, and that the function
/// is called with the same object, interface and number.
/// </para>
/// </remarks>
internal sealed class InterfaceLookup : INativeMemory
{
	private const int MaximumBlocks = 32;
	private const int ElementStartOffset = 8;

	/// <summary>
	/// The bits of a distance that say which part of an element it leads to. An element has the size of two pointers.
	/// </summary>
	private const uint ElementMask = 0xF;

	private readonly LifterServices services;
	private readonly TermFactory terms;
	private readonly ControlFlowGraph graph;
	private readonly ManagedMemory memory;
	private readonly SortedDictionary<ulong, NativeState> states = [];
	private readonly HashSet<ulong> joined = [];
	private readonly Stack<ulong> pending = new();
	private readonly SortedDictionary<ulong, (ulong Address, NativeState State, InterfacePosition Position, ManagedType Interface)> found = [];
	private readonly SortedDictionary<ulong, (NativeInstruction Call, NativeState State)> missing = [];
	private (InterfacePosition Position, ManagedType Interface)? match;

	/// <summary>
	/// Prepares a search.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="graph">The code that contains the search.</param>
	/// <param name="memory">The memory of the method.</param>
	public InterfaceLookup(LifterServices services, TermFactory terms, ControlFlowGraph graph, ManagedMemory memory)
	{
		this.services = services;
		this.terms = terms;
		this.graph = graph;
		this.memory = memory;
	}

	/// <summary>
	/// Whether a branch can start a search: it depends on a small number in the class of an object, which is how many interfaces the
	/// list has.
	/// </summary>
	public static bool IsStart(Term condition)
	{
		return condition.Contains(TermContents.RuntimeValue) && ValueRules.FindRuntimeValue(condition).Kind is RuntimeValueKind.ClassNumber;
	}

	/// <summary>
	/// Follows the search to its end.
	/// </summary>
	/// <param name="state">The state at the first branch. It is not changed.</param>
	/// <param name="branch">The first branch.</param>
	/// <returns>
	/// Where the method goes on, with the entry of the table in a register. There are two places if the compiler has made a copy of the
	/// code behind the search, one for the way on which the interface is found and one for the other.
	/// </returns>
	/// <exception cref="StubException">The code does anything else.</exception>
	public ImmutableArray<(ulong Address, NativeState State)> Run(NativeState state, NativeInstruction branch)
	{
		Arrive(branch.NearBranchTarget, state);
		Arrive(branch.NextIP, state);
		while (pending.TryPop(out ulong address))
		{
			Follow(address);
		}
		if (found.Count == 0 || missing.Count == 0)
		{
			throw Refuse("without an end");
		}
		WayJoiner ways = new(terms, graph, memory);
		RuntimeValue? entry = null;
		foreach ((NativeInstruction call, NativeState before) in missing.Values)
		{
			Check(ref entry, CallRuntime(call, before));
			ways.Add(call.NextIP, before);
		}
		foreach ((ulong address, NativeState after, InterfacePosition position, ManagedType type) in found.Values)
		{
			match = (position, type);
			(ulong next, RuntimeValue value) = FindEntry(ways, address, after);
			Check(ref entry, value);
			ways.Add(next, after);
			match = null;
		}
		return [.. ways.Ways];
	}

	/// <inheritdoc/>
	public Term Load(NativeState state, ulong origin, Term address, int width)
	{
		if (TryGetPosition(address, out InterfacePosition? position, out int part))
		{
			return (part, width) switch
			{
				(0, 64) => terms.Runtime(new RuntimeValue(RuntimeValueKind.ListedInterface, position), 64),
				(ElementStartOffset, 32) => terms.Runtime(new RuntimeValue(RuntimeValueKind.ListedStart, position), 32),
				_ => throw Refuse("with an unknown part of an interface"),
			};
		}
		if (width == 64 && TryGetEntry(address, out RuntimeValue? entry, out int offset))
		{
			return memory.Load(state, origin, terms.Add(terms.Runtime(entry, 64), terms.Constant((UInt128)offset, 64)), width);
		}
		return memory.Load(state, origin, address, width);
	}

	/// <inheritdoc/>
	public void Store(NativeState state, ulong origin, Term address, Term value)
	{
		throw Refuse("with a store");
	}

	/// <summary>
	/// Notes that control can reach an address with a state. Where several ways meet, whatever differs between them is unknown.
	/// </summary>
	private void Arrive(ulong address, NativeState state)
	{
		if (!states.TryGetValue(address, out NativeState? known))
		{
			if (states.Count >= MaximumBlocks)
			{
				throw Refuse("that is too large");
			}
			states.Add(address, state.Clone());
			pending.Push(address);
			return;
		}
		bool isChanged = joined.Add(address);
		known.Flags = NativeFlags.CreateUndefined(terms);
		foreach (NativeRegister register in state.Registers.All)
		{
			isChanged |= Join(address, known, state, register);
		}
		if (isChanged)
		{
			pending.Push(address);
		}
	}

	private bool Join(ulong address, NativeState known, NativeState state, NativeRegister register)
	{
		if (known.HasSameValue(state, register))
		{
			return false;
		}
		Term value = known.Read(register);
		Term other = state.Read(register);
		Term unknown = terms.Runtime(new RuntimeValue(RuntimeValueKind.LoopValue, register, address), value.Width);
		if (value == unknown)
		{
			return false;
		}
		Term joined = register.IsVector ? unknown : JoinPlaces(value, other, terms.Runtime(new RuntimeValue(RuntimeValueKind.ListDistance, register, address), value.Width)) ?? unknown;
		if (value == joined)
		{
			return false;
		}
		known.Write(register, joined);
		return true;
	}

	/// <summary>
	/// Joins two places in the list of interfaces, if a loop moves the address itself from one element to the next.
	/// </summary>
	/// <param name="value">What is known at the start of the loop.</param>
	/// <param name="other">What another way there brings.</param>
	/// <param name="distance">The number that stands for all distances from the start of the list there. It is a multiple of the size of an element.</param>
	/// <returns>The place, or null if the values are something else or not the same part of an element.</returns>
	private Term? JoinPlaces(Term value, Term other, Term distance)
	{
		return FindList(value) is { } list && FindList(other) == list && FindPart(value) is { } part && FindPart(other) == part
			? terms.Add(terms.Add(list, distance), terms.Constant(part, value.Width))
			: null;

		UInt128? FindPart(Term place)
		{
			Term offset = terms.Subtract(place, list);
			// Distances from other places in the loop are multiples too, and so are their sums.
			return offset.IsConstant || (offset.Kind is TermKind.Linear && offset.Arguments.All(IsDistance)) ? offset.Value & ElementMask
				: IsDistance(offset) ? UInt128.Zero
				: null;
		}
	}

	private static bool IsDistance(Term term)
	{
		return term is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ListDistance } };
	}

	/// <summary>
	/// The start of the list of interfaces that an address belongs to, or null.
	/// </summary>
	private static Term? FindList(Term address)
	{
		return IsList(address) ? address : address.Kind is TermKind.Linear ? address.Arguments.FirstOrDefault(IsList) : null;

		static bool IsList(Term term)
		{
			return term is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.InterfaceList } };
		}
	}

	/// <summary>
	/// Executes a block of the search.
	/// </summary>
	private void Follow(ulong address)
	{
		NativeState state = states[address].Clone();
		NativeBlock block = graph.GetBlock(address);
		foreach (NativeInstruction instruction in block.Instructions)
		{
			switch (instruction.FlowControl)
			{
				case FlowControl.Next:
					instruction.Execute(terms, state, this);
					break;
				case FlowControl.UnconditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target):
					Arrive(target, state);
					return;
				case FlowControl.ConditionalBranch when graph.TryGetInnerTarget(instruction, out ulong target) && instruction.GetCondition(terms, state) is { } condition:
					Branch(instruction, condition, target, state);
					return;
				case FlowControl.Call when instruction.HasTarget:
					missing[instruction.IP] = (instruction, state);
					return;
				default:
					throw Refuse($"with {instruction.Name}");
			}
		}
		Arrive(block.End, state);
	}

	private void Branch(NativeInstruction branch, Term condition, ulong target, NativeState state)
	{
		// An earlier visit knew more about the registers and may have seen something else.
		found.Remove(branch.IP);
		if (condition.IsConstant)
		{
			Arrive(condition.IsZero ? branch.NextIP : target, state);
			return;
		}
		if (TryGetMatch(condition, out InterfacePosition? position, out ManagedType? type, out bool isFoundIfTrue))
		{
			found[branch.IP] = (isFoundIfTrue ? target : branch.NextIP, state, position, type);
			Arrive(isFoundIfTrue ? branch.NextIP : target, state);
			return;
		}
		// The search only ends sooner or later, and both ends are right.
		Arrive(target, state);
		Arrive(branch.NextIP, state);
	}

	/// <summary>
	/// Recognizes the comparison of an element of the list with an interface.
	/// </summary>
	private bool TryGetMatch(Term condition, [NotNullWhen(true)] out InterfacePosition? position, [NotNullWhen(true)] out ManagedType? type, out bool isFoundIfTrue)
	{
		isFoundIfTrue = condition.Kind is not TermKind.Not;
		position = null;
		type = null;
		Term comparison = isFoundIfTrue ? condition : condition.Arguments[0];
		if (comparison.Kind is not TermKind.Equal)
		{
			return false;
		}
		Term? element = comparison.Arguments.FirstOrDefault(a => a is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ListedInterface } });
		Term? handle = comparison.Arguments.FirstOrDefault(a => a.Kind is TermKind.TypeHandle);
		if (element is null || handle is null || comparison != terms.Equal(element, handle))
		{
			return false;
		}
		position = (InterfacePosition)((RuntimeValue)element.Tag!).Subject!;
		type = (ManagedType)handle.Tag!;
		return true;
	}

	/// <summary>
	/// Calls the function of the runtime that finds what the list does not have.
	/// </summary>
	/// <remarks>
	/// Nothing has to be known about the function itself. Whatever takes the place of the entry if the search fails, and gets exactly
	/// what describes the entry, has to find it.
	/// </remarks>
	private RuntimeValue CallRuntime(NativeInstruction call, NativeState state)
	{
		if (services.Methods.HasOwner(call.NearBranchTarget) || services.Helpers.Find(call.NearBranchTarget) is not null and not { Role: HelperRole.FindInterfaceMethod })
		{
			throw Refuse("with an unexpected call");
		}
		Term instance = services.GetHelperArgument(state, 0);
		if (StackBox.FindType(terms, state, instance) is { } structure)
		{
			// The class is known without the object, so the rest of the search does not look at the object either.
			instance = terms.TypeHandle(structure);
		}
		Term type = services.GetHelperArgument(state, 1);
		Term number = terms.Truncate(services.GetHelperArgument(state, 2), 16);
		if (type is not { Kind: TermKind.TypeHandle, Tag: ManagedType @interface } || !number.IsConstant)
		{
			throw Refuse("for an interface that is not constant");
		}
		RuntimeValue entry = new(RuntimeValueKind.InterfaceEntry, new InterfaceTable(instance, @interface), (ulong)number.Value);
		services.Clobber(terms, state, 0);
		state.Write(state.Registers.Result, terms.Runtime(entry, 64));
		return entry;
	}

	/// <summary>
	/// Goes on from the place where the interface was found until the entry is known.
	/// </summary>
	private (ulong Address, RuntimeValue Entry) FindEntry(WayJoiner ways, ulong address, NativeState state)
	{
		for (int i = 0; i < WayJoiner.MaximumSteps; i++)
		{
			if (Simplify(state) is { } entry)
			{
				return (address, entry);
			}
			if (!ways.TryStep(ref address, state, this))
			{
				break;
			}
		}
		throw Refuse("whose result is not an entry of the table");
	}

	/// <summary>
	/// Replaces the address of an entry that comes from the list by the entry itself.
	/// </summary>
	/// <returns>The entry, or null if no register has one.</returns>
	private RuntimeValue? Simplify(NativeState state)
	{
		RuntimeValue? result = null;
		foreach (NativeRegister register in state.Registers.All.Where(r => !r.IsVector))
		{
			Term value = state.Read(register);
			if (TryGetEntry(value, out RuntimeValue? entry, out int offset) && offset == 0)
			{
				state.Write(register, terms.Runtime(entry, 64));
				result = entry;
			}
			else if (value is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.VirtualMethodPointer, Subject: InterfaceTable } pointer })
			{
				result ??= pointer with { Kind = RuntimeValueKind.InterfaceEntry };
			}
		}
		return result;
	}

	/// <summary>
	/// Recognizes the address of an element of the list or of its second part.
	/// </summary>
	private bool TryGetPosition(Term address, [NotNullWhen(true)] out InterfacePosition? position, out int part)
	{
		position = null;
		part = 0;
		Term? list = FindList(address);
		if (list is not { Tag: RuntimeValue { Subject: Term instance } })
		{
			return false;
		}
		Term offset = terms.Subtract(address, list);
		// The elements have twice the size of a pointer, and the loop goes from one to the next.
		if (((offset.Kind is TermKind.Linear or TermKind.Constant ? offset.Value : UInt128.Zero) & ElementMask) == ElementStartOffset)
		{
			part = ElementStartOffset;
			offset = terms.Subtract(offset, terms.Constant(ElementStartOffset, 64));
		}
		position = new InterfacePosition(instance, offset);
		return true;
	}

	/// <summary>
	/// Recognizes an address inside an entry of the table whose number comes from the element that was found.
	/// </summary>
	/// <param name="address">The address.</param>
	/// <param name="entry">The entry.</param>
	/// <param name="offset">The number of bytes behind the start of the entry.</param>
	private bool TryGetEntry(Term address, [NotNullWhen(true)] out RuntimeValue? entry, out int offset)
	{
		entry = null;
		offset = 0;
		if (match is not ({ } position, { } type) || address is not { Kind: TermKind.Linear, Arguments.Length: 2 }
			|| !services.Layout.TryGet(RuntimeOffset.ClassVirtualTable, out int table) || !services.Layout.TryGet(RuntimeOffset.VirtualEntrySize, out int size))
		{
			return false;
		}
		Term objectClass = position.Instance.Kind is TermKind.TypeHandle ? position.Instance : terms.Runtime(new RuntimeValue(RuntimeValueKind.ObjectClass, position.Instance), 64);
		int first = address.Arguments.IndexOf(objectClass);
		if (first < 0 || address.Factors[first] != UInt128.One || address.Factors[1 - first] != (UInt128)size)
		{
			return false;
		}
		// The start is a 32-bit number, and the number of the method is added to it before or after it is widened. Neither is negative, so
		// it does not matter how: Unity 2019 has no signs here.
		Term number = address.Arguments[1 - first];
		if (number is not { Kind: TermKind.SignExtend or TermKind.ZeroExtend, Arguments: [Term sum] })
		{
			return false;
		}
		Term start = terms.Runtime(new RuntimeValue(RuntimeValueKind.ListedStart, position), 32);
		Term inner = terms.Subtract(sum, start);
		Int128 rest = TermFactory.ToSigned(address.Value, 64) - table;
		if (!inner.IsConstant || rest < Int128.Zero)
		{
			return false;
		}
		Int128 slot = TermFactory.ToSigned(inner.Value, 32) + (rest / size);
		if (slot < Int128.Zero || slot > ushort.MaxValue)
		{
			return false;
		}
		offset = (int)(rest % size);
		entry = new RuntimeValue(RuntimeValueKind.InterfaceEntry, new InterfaceTable(position.Instance, type), (ulong)slot);
		return true;
	}

	private static void Check(ref RuntimeValue? entry, RuntimeValue other)
	{
		if (entry is not null && entry != other)
		{
			throw Refuse("with two results");
		}
		entry = other;
	}

	private static StubException Refuse(string found)
	{
		return new StubException(StubReason.VirtualCall, $"search for an interface {found}");
	}
}
