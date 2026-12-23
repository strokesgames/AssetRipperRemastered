using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Reads the offsets of the runtime's structures from code whose meaning is known without them.
/// </summary>
/// <remarks>
/// <para>
/// There are two sources. The runtime exports functions that do nothing but read one field, and a few that use several fields in a
/// documented way; what they read is the field. And generated code as a whole uses some fields so often and so uniformly that the
/// place it reads is the field.
/// </para>
/// <para>
/// Every offset is found on its own. The virtual table is the exception: an entry consists of two pointers, and code only shows the sum
/// of the start of the table and the place in the entry.
/// </para>
/// </remarks>
internal sealed class RuntimeLayoutProbe
{
	/// <summary>
	/// The number of times that generated code has to use a field in the same way.
	/// </summary>
	private const int MinimumUses = 3;

	/// <summary>
	/// How many of a hundred uses have to agree. The rest is code that looks similar.
	/// </summary>
	private const int MinimumShare = 90;

	private readonly IImageSymbols symbols;
	private readonly NativeTracer tracer;
	private readonly ICatchTable catches;
	private readonly RuntimeFunctions functions;
	private readonly GeneratedCodeCensus census;
	private readonly Func<ulong, bool> initializesClass;
	private readonly Func<StaticAccess, bool> isStaticField;
	private readonly NativeRegister first;
	private readonly NativeRegister second;

	/// <param name="symbols">The exported functions.</param>
	/// <param name="tracer">Shows what they do.</param>
	/// <param name="catches">Tells functions apart.</param>
	/// <param name="functions">The functions inside the runtime.</param>
	/// <param name="census">What generated code does.</param>
	/// <param name="initializesClass">Whether all that a function does is to run the static constructor of the class it gets.</param>
	/// <param name="isStaticField">Whether an access has the offset and size of a static field of the class.</param>
	public RuntimeLayoutProbe(IImageSymbols symbols, NativeTracer tracer, ICatchTable catches, RuntimeFunctions functions, GeneratedCodeCensus census,
		Func<ulong, bool> initializesClass, Func<StaticAccess, bool> isStaticField)
	{
		this.symbols = symbols;
		this.tracer = tracer;
		this.catches = catches;
		this.functions = functions;
		this.census = census;
		this.initializesClass = initializesClass;
		this.isStaticField = isStaticField;
		first = tracer.ArgumentRegisters[0];
		second = tracer.ArgumentRegisters[1];
	}

	/// <summary>
	/// Everything that the binary shows about offsets, in a fixed order.
	/// </summary>
	public ImmutableArray<(RuntimeOffset Offset, int Value)> Find()
	{
		ImmutableArray<(RuntimeOffset, int)>.Builder result = ImmutableArray.CreateBuilder<(RuntimeOffset, int)>();
		Add(RuntimeOffset.ObjectClass, FindReadField("il2cpp_object_get_class", 8));
		Add(RuntimeOffset.ClassType, FindReturnedAddress("il2cpp_class_get_type"));
		Add(RuntimeOffset.ClassElementClass, FindReadField("il2cpp_class_get_element_class", 8));
		Add(RuntimeOffset.ClassStaticFields, FindReadField("il2cpp_class_get_static_field_data", 8));
		Add(RuntimeOffset.ClassStaticFields, FindStaticFields());
		Add(RuntimeOffset.MethodClass, FindReadField("il2cpp_method_get_class", 8));
		Add(RuntimeOffset.MethodClass, FindReadField("il2cpp_method_get_declaring_type", 8));
		Add(RuntimeOffset.ArrayLength, FindReadField("il2cpp_array_length", 4));
		Add(RuntimeOffset.ArrayLength, FindReturnedNumber("il2cpp_offset_of_array_length_in_array_object_header"));
		Add(RuntimeOffset.ArrayFirstElement, FindReturnedNumber("il2cpp_array_object_header_size"));
		Add(RuntimeOffset.StringLength, FindReadField("il2cpp_string_length", 4));
		Add(RuntimeOffset.StringFirstCharacter, FindReturnedAddress("il2cpp_string_chars"));
		Add(RuntimeOffset.ClassConstructorFinished, FindConstructorFinished());
		Add(RuntimeOffset.ClassHasConstructor, FindHasConstructor());

		// Without the class, its fields would look like a table of the method.
		int[] classOffsets = [.. result.Where(f => f.Item1 is RuntimeOffset.MethodClass).Select(f => f.Item2).Distinct()];
		if (classOffsets is [int classOffset])
		{
			Add(RuntimeOffset.ClassRuntimeGenericContext, FindMostCommon(census.ClassContexts.Where(p => p.Key.ClassOffset == classOffset).ToDictionary(p => p.Key.ContextOffset, p => p.Value)));
			Add(RuntimeOffset.MethodRuntimeGenericContext, FindMostCommon(census.MethodContexts.Where(p => p.Key != classOffset).ToDictionary()));
			int? virtualPointer = FindMostCommon(census.VirtualMethodPointers);
			Add(RuntimeOffset.MethodVirtualPointer, virtualPointer);
			// Shared code calls through both pointers, so the one that is known already must not hide the other one.
			Add(RuntimeOffset.MethodPointer, FindMostCommon(census.MethodPointers.Where(p => p.Key != virtualPointer).ToDictionary()));
		}

		(int? hierarchy, int? depth) = FindHierarchy();
		Add(RuntimeOffset.ClassTypeHierarchy, hierarchy);
		Add(RuntimeOffset.ClassTypeHierarchyDepth, depth);

		VirtualLookup? lookup = FindVirtualLookup();
		Add(RuntimeOffset.MethodSlot, lookup?.Slot);
		Add(RuntimeOffset.VirtualEntrySize, lookup?.EntrySize);
		Add(RuntimeOffset.ClassInterfaceOffsets, FindInterfaceOffsets());
		int? distance = FindMostCommon(census.VirtualMethodDistances);
		Add(RuntimeOffset.VirtualEntryMethod, distance);
		int? table = lookup?.MethodStart - distance;
		Add(RuntimeOffset.ClassVirtualTable, table);
		if (lookup is { EntrySize: > 0 and { } size } && table is { } start)
		{
			Add(RuntimeOffset.VirtualEntryPointer, FindMostCommon(census.VirtualEntries.GroupBy(p => (p.Key - start) % size).ToDictionary(g => g.Key, g => g.Sum(p => p.Value))));
		}
		return result.ToImmutable();

		void Add(RuntimeOffset offset, int? value)
		{
			if (value is { } known)
			{
				result.Add((offset, known));
			}
		}
	}

	/// <summary>
	/// The offset from which an exported function reads the field that it returns.
	/// </summary>
	private int? FindReadField(string export, int size)
	{
		return FindReturned(export) is { } value && NativeFunctionTrace.TryGetLoad(value, out LoadedValue? load) && load.Size == size
			&& NativeFunctionTrace.TryGetEntryOffset(load.Address, first, out long offset)
				? ToOffset(offset)
				: null;
	}

	private int? FindReturnedNumber(string export)
	{
		return FindReturned(export) is { IsConstant: true } value ? ToOffset((long)(value.Value & uint.MaxValue)) : null;
	}

	private int? FindReturnedAddress(string export)
	{
		return FindReturned(export) is { } value && NativeFunctionTrace.TryGetEntryOffset(value, first, out long offset) ? ToOffset(offset) : null;
	}

	/// <summary>
	/// The value that an exported function returns if it does nothing else.
	/// </summary>
	private Term? FindReturned(string export)
	{
		return symbols.FindExport(export) is { } address && tracer.Trace(address, functions.Contains).Paths is [{ Events: [], End: NativePathEnd.Returns, Value: { } value }]
			? value
			: null;
	}

	/// <summary>
	/// The offset at which most code finds the pointer to the static fields of a class.
	/// </summary>
	private int? FindStaticFields()
	{
		return FindMostCommon(census.StaticAccesses.Where(p => isStaticField(p.Key))
			.GroupBy(p => p.Key.PointerOffset)
			.ToDictionary(g => g.Key, g => g.Sum(p => p.Value)));
	}

	/// <summary>
	/// The offset of the number that generated code looks at before it runs a static constructor.
	/// </summary>
	private int? FindConstructorFinished()
	{
		return FindMostCommon(census.Calls
			.Where(p => p.Value.SkippedByOffset.Count > 0 && initializesClass(p.Key))
			.SelectMany(p => p.Value.SkippedByOffset)
			.GroupBy(p => p.Key)
			.ToDictionary(g => g.Key, g => g.Sum(p => p.Value)));
	}

	/// <summary>
	/// The bit that generated code tests before it looks at that number.
	/// </summary>
	private int? FindHasConstructor()
	{
		return FindMostCommon(census.Calls
			.Where(p => p.Value.TestedBits.Count > 0 && initializesClass(p.Key))
			.SelectMany(p => p.Value.TestedBits)
			.GroupBy(p => p.Key)
			.ToDictionary(g => g.Key, g => g.Sum(p => p.Value)));
	}

	/// <summary>
	/// The array of base classes and its length, which the test for a base class compares.
	/// </summary>
	/// <remarks>
	/// A class is derived from another one if the entry of its array at the depth of the other one, counted from one, is the other one.
	/// </remarks>
	private (int? Hierarchy, int? Depth) FindHierarchy()
	{
		foreach (Term condition in FindConditions("il2cpp_class_has_parent"))
		{
			foreach (LoadedValue entry in FindLoads(condition))
			{
				if (entry is { Size: 8, Address: { Kind: TermKind.Linear, Arguments.Length: 2 } address }
					&& TryGetFactor(address, UInt128.One, out Term? array)
					&& TryGetFactor(address, 8, out Term? depth)
					&& unchecked((long)(ulong)address.Value) == -8
					&& NativeFunctionTrace.TryGetLoad(array, out LoadedValue? arrayLoad)
					&& NativeFunctionTrace.TryGetLoad(depth, out LoadedValue? depthLoad)
					&& depthLoad.Size == 1
					&& NativeFunctionTrace.TryGetEntryOffset(arrayLoad.Address, first, out long arrayOffset)
					&& NativeFunctionTrace.TryGetEntryOffset(depthLoad.Address, second, out long depthOffset))
				{
					return (ToOffset(arrayOffset), ToOffset(depthOffset));
				}
			}
		}
		return (null, null);
	}

	/// <summary>
	/// How the function that finds the override of a method in the class of an object computes the place in the table.
	/// </summary>
	private VirtualLookup? FindVirtualLookup()
	{
		foreach (NativePath path in TraceFunction("il2cpp_object_get_virtual_method"))
		{
			if (path.Value is { } value && NativeFunctionTrace.TryGetLoad(value, out LoadedValue? method)
				&& method is { Size: 8, Address: { Kind: TermKind.Linear, Arguments.Length: 2 } address }
				&& TryGetFactor(address, UInt128.One, out Term? type) && IsClassOfFirst(type)
				&& address.Arguments[0] == type != (address.Arguments[1] == type))
			{
				int other = address.Arguments[0] == type ? 1 : 0;
				(Term number, long factor) = SplitProduct(address.Arguments[other]);
				if (NativeFunctionTrace.TryGetLoad(number, out LoadedValue? slot) && slot.Size == 2
					&& NativeFunctionTrace.TryGetEntryOffset(slot.Address, second, out long slotOffset))
				{
					return new VirtualLookup(ToOffset(slotOffset), ToOffset((long)address.Factors[other] * factor), ToOffset(unchecked((long)(ulong)address.Value)));
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Splits a widened product of a small number and a small constant, which cannot overflow before it is widened.
	/// </summary>
	private static (Term Number, long Factor) SplitProduct(Term value)
	{
		return value is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.Linear, Width: 32, Arguments.Length: 1 } product] }
			&& product.Value == UInt128.Zero && product.Factors[0] <= ushort.MaxValue && TermFacts.GetUnsignedWidth(product.Arguments[0]) <= 16
				? (product.Arguments[0], (long)product.Factors[0])
				: (value, 1);
	}

	/// <summary>
	/// The array of interfaces, whose first entry the same function compares with the interface of the method.
	/// </summary>
	private int? FindInterfaceOffsets()
	{
		foreach (Term condition in FindConditions("il2cpp_object_get_virtual_method"))
		{
			if (condition is not { Kind: TermKind.Equal })
			{
				continue;
			}
			foreach (LoadedValue entry in FindLoads(condition))
			{
				if (entry.Size == 8 && NativeFunctionTrace.TryGetLoad(entry.Address, out LoadedValue? array) && array.Size == 8
					&& NativeFunctionTrace.TryGetOffset(array.Address, out Term? type, out long offset) && IsClassOfFirst(type))
				{
					return ToOffset(offset);
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Whether a value is the class of the object in the first argument, which is the first thing in an object.
	/// </summary>
	private bool IsClassOfFirst(Term value)
	{
		return NativeFunctionTrace.TryGetLoad(value, out LoadedValue? load) && load.Size == 8 && NativeFunctionTrace.IsEntry(load.Address, first);
	}

	/// <summary>
	/// The conditions that a function tests or returns.
	/// </summary>
	private IEnumerable<Term> FindConditions(string export)
	{
		return TraceFunction(export).SelectMany(p => p.Events.OfType<NativeCondition>().Select(c => c.Condition).Concat(p.Value is null ? [] : [p.Value]));
	}

	private IEnumerable<NativePath> TraceFunction(string export)
	{
		return symbols.FindExport(export) is { } address
			? tracer.Trace(address, a => catches.TryGetHandlers(a, out ulong function, out _) && function == a && a != address && !IsOnlyJump(address, a)).Paths
			: [];
	}

	/// <summary>
	/// Whether an exported function is nothing but a jump to another one, which is then the one to look at.
	/// </summary>
	private bool IsOnlyJump(ulong address, ulong target)
	{
		return tracer.Trace(address, a => a == target).Paths is [{ Events: [NativeCall call] }]
			&& call.Target == target
			&& NativeFunctionTrace.IsEntry(call.Arguments[0], first)
			&& NativeFunctionTrace.IsEntry(call.Arguments[1], second);
	}

	/// <summary>
	/// The values read from memory that occur in a term.
	/// </summary>
	private static IEnumerable<LoadedValue> FindLoads(Term term)
	{
		Stack<Term> pending = new([term]);
		while (pending.TryPop(out Term? current))
		{
			if (current.Tag is LoadedValue load)
			{
				yield return load;
			}
			foreach (Term argument in current.Arguments)
			{
				pending.Push(argument);
			}
		}
	}

	private static bool TryGetFactor(Term sum, UInt128 factor, [NotNullWhen(true)] out Term? argument)
	{
		int index = sum.Factors.IndexOf(factor);
		argument = index >= 0 ? sum.Arguments[index] : null;
		return argument is not null;
	}

	/// <summary>
	/// The number that nearly all of the counted uses share, or null.
	/// </summary>
	private static int? FindMostCommon(IReadOnlyDictionary<int, int> counts)
	{
		if (counts.Count == 0)
		{
			return null;
		}
		(int value, int count) = counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key).First();
		long total = counts.Values.Sum(c => (long)c);
		return count >= MinimumUses && count * 100L >= total * MinimumShare ? value : null;
	}

	/// <summary>
	/// Limits an offset to a number that is certainly none if it is not small.
	/// </summary>
	private static int ToOffset(long value)
	{
		return value is >= 0 and <= ushort.MaxValue ? (int)value : -1;
	}

	/// <summary>
	/// The numbers in the address of an entry of the virtual table.
	/// </summary>
	/// <param name="Slot">The offset of the slot in a method.</param>
	/// <param name="EntrySize">The size of an entry.</param>
	/// <param name="MethodStart">The offset of the method in the first entry, counted from the class.</param>
	private sealed record VirtualLookup(int Slot, int EntrySize, int MethodStart);
}
