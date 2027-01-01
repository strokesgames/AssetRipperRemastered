using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// One possible state of the world in which a method can run: a value for every argument, result and memory location.
/// </summary>
/// <remarks>
/// <para>
/// The values depend only on a number and on what they belong to, so two bodies that run in the same state see the same values. That
/// makes a different outcome a real difference, and no missing rule.
/// </para>
/// <para>
/// Every called method changes the memory in an unknown way. A static constructor changes nothing here, which is a possible case too,
/// and it keeps an additional class initialization from changing every value behind it.
/// </para>
/// </remarks>
internal sealed class ConcreteValues : IIlDecisions
{
	private const int MaximumDecisions = 200;
	private static readonly ulong[] SpecialValues = [0, 1, 2, 3, 5, 7, 10, 31, 100, 255, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 0xFFFFFFFFFFFFFFFF, 0x8000000000000000];
	private static readonly double[] SpecialNumbers = [0, 1, -1, 0.5, 2, 100, -3.25, 1e-6, double.NaN, double.PositiveInfinity];
	private readonly ManagedModel model;
	private readonly ITypeLayout layout;
	private readonly EffectRecorder recorder;
	private readonly ImmutableArray<UInt128> constants;
	private readonly int seed;
	private readonly TermEvaluator evaluator;
	private readonly List<(int Calls, int Start)> epochs = [(0, 0)];
	private readonly HashSet<ManagedType> initialized;
	private readonly HashSet<Term> nonNull;
	private readonly Dictionary<ulong, (ManagedType Type, Term? Length)> created = [];
	private readonly Dictionary<Term, ulong> objects = [];
	private readonly Dictionary<ManagedType, int>? objectCounts;
	private readonly Dictionary<int, List<(int Call, int Argument)>> passed = [];
	private int unknownUse = int.MaxValue;
	private int seen;
	private int calls;
	private int decisions;

	/// <summary>
	/// Whether something depends on a local or argument in memory in a way that is not known exactly.
	/// </summary>
	/// <remarks>
	/// The numbers of these variables are not the same in two bodies from two compilers. So a variable that another method gets has the
	/// value that this call has put there. If there is no such call, or if the bodies come from the same compiler, nobody asks further.
	/// </remarks>
	public bool UsesVariables { get; private set; }

	/// <param name="model">The types.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="recorder">The effects of the body that runs in this state.</param>
	/// <param name="constants">Numbers that are worth trying, because the bodies compare something with them.</param>
	/// <param name="seed">The number of the state.</param>
	/// <param name="countsByType">Whether new objects are only counted among those of the same type, because the bodies come from two
	/// compilers that can create the objects of different types in another order.</param>
	public ConcreteValues(ManagedModel model, ITypeLayout layout, EffectRecorder recorder, ImmutableArray<UInt128> constants, int seed, bool countsByType = false)
	{
		objectCounts = countsByType ? [] : null;
		this.model = model;
		this.layout = layout;
		this.recorder = recorder;
		this.constants = constants;
		this.seed = seed;
		evaluator = new TermEvaluator(FindInput);
		// Only what is known at the start counts. The recorder adds more later, but a value must not change.
		initialized = [.. recorder.InitializedClasses];
		nonNull = [.. recorder.KnownNonNull];
	}

	public bool Decide(Term condition)
	{
		return ++decisions <= MaximumDecisions
			? Evaluate(condition) != UInt128.Zero
			: throw new StubException(StubReason.WorkLimit);
	}

	/// <summary>
	/// The number that a term has in this state.
	/// </summary>
	public UInt128 Evaluate(Term term)
	{
		Update();
		return evaluator.Evaluate(term);
	}

	/// <summary>
	/// Whether a call throws an exception in this state.
	/// </summary>
	/// <param name="call">The number of the call.</param>
	public bool DoesThrow(int call)
	{
		return Hash($"exception {call}") % 6 == 0;
	}

	/// <summary>
	/// The text of a value, which shows every leaf of a structure.
	/// </summary>
	public string Describe(Term term, ManagedType type)
	{
		if (type.Kind is not ManagedTypeKind.Struct)
		{
			return $"{Evaluate(term):x}";
		}
		if (term.Kind is TermKind.Aggregate)
		{
			return $"({string.Join(" ", term.Arguments.Select(a => $"{Evaluate(a):x}"))})";
		}
		ImmutableArray<LayoutLeaf> leaves = layout.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout);
		return $"({string.Join(" ", leaves.Select((l, i) => $"{GetMember(term, i, l.Type):x}"))})";
	}

	/// <summary>
	/// The place that an address names.
	/// </summary>
	/// <exception cref="StubException">The address is behind more references than the stack has room for.</exception>
	public string Locate(Term address)
	{
		if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
		{
			// A loop that goes from object to object ends here if the objects never end.
			throw new StubException(StubReason.WorkLimit);
		}
		switch (address.Kind)
		{
			case TermKind.FieldAddress:
				ManagedField field = (ManagedField)address.Tag!;
				if (address.Arguments.IsEmpty)
				{
					return $"static {field}";
				}
				return field.Owner.Kind is ManagedTypeKind.Reference
					? $"object {Evaluate(address.Arguments[0]):x}.{field.Name}"
					: $"{Locate(address.Arguments[0])}.{field.Name}";
			case TermKind.ElementAddress:
				return $"array {Evaluate(address.Arguments[0]):x}[{Evaluate(address.Arguments[1])}]";
			case TermKind.BoxedValueAddress:
				return $"box {Evaluate(address.Arguments[0]):x}";
			case TermKind.VariableAddress:
				UsesVariables |= objectCounts is null;
				return $"variable {address.Value}";
			default:
				// Two references to values of different types never lead to the same place.
				return address.Type is { Kind: ManagedTypeKind.ByReference, ElementType: { } element } ? $"reference {Evaluate(address):x} to {element}" : $"reference {Evaluate(address):x}";
		}
	}

	/// <summary>
	/// What a place holds at the start of an epoch.
	/// </summary>
	private UInt128 Read(Term address, string place, int epoch, ManagedType type)
	{
		if (epoch >= epochs.Count)
		{
			// Behind an exception the memory is counted again, and a value from before it can have a number that does not exist now.
			throw IlEvaluationException.Unknown("a value that was read before an exception");
		}
		(int version, int start) = epochs[epoch];
		for (int i = start - 1; i >= 0 && recorder.Effects[i].Kind is not (EffectKind.Call or EffectKind.VirtualCall); i--)
		{
			Effect effect = recorder.Effects[i];
			if (effect.Kind is EffectKind.Store && Locate(effect.Arguments[0]) == place)
			{
				return Evaluate(effect.Arguments[1]);
			}
		}
		return objectCounts is not null && VariableUse.FindVariable(address) is { } variable
			? ReadVariable(variable, place, version, type)
			: Choose(type, $"memory {version} {place}");
	}

	/// <summary>
	/// What the last call that got the address of a variable has left there.
	/// </summary>
	private UInt128 ReadVariable(int variable, string place, int version, ManagedType type)
	{
		if (version >= unknownUse || !passed.TryGetValue(variable, out List<(int Call, int Argument)>? calls) || calls[0].Call > version)
		{
			UsesVariables = true;
			return Choose(type, $"memory {version} {place}");
		}
		(int call, int argument) = calls.Last(c => c.Call <= version);
		return Choose(type, $"argument {argument} of call {call}{place[$"variable {variable}".Length..]}");
	}

	/// <summary>
	/// What a place holds after a number of calls if the body stores nothing there.
	/// </summary>
	public UInt128 ReadUnchanged(string place, int calls, ManagedType type)
	{
		return Choose(type, $"memory {calls} {place}");
	}

	/// <summary>
	/// Finds out at which effects a new epoch of the memory started, by the same rules as the recorder.
	/// </summary>
	private void Update()
	{
		for (; seen < recorder.Effects.Count; seen++)
		{
			Effect effect = recorder.Effects[seen];
			bool isNewEpoch = false;
			switch (effect.Kind)
			{
				case EffectKind.Call or EffectKind.VirtualCall:
					calls++;
					isNewEpoch = true;
					NoteVariables(effect);
					break;
				case EffectKind.ClassInitialization:
					initialized.Add(effect.Type!);
					isNewEpoch = true;
					break;
				case EffectKind.MemoryBarrier:
					isNewEpoch = true;
					break;
				case EffectKind.Allocate or EffectKind.Box or EffectKind.AllocateArray:
					ulong number = CountObject(effect);
					objects[effect.Result!] = number;
					created[number] = (effect.Result!.Type!, effect.Kind is EffectKind.AllocateArray ? effect.Arguments[0] : null);
					isNewEpoch = effect.Kind is not EffectKind.AllocateArray && effect.Type!.HasStaticConstructor && initialized.Add(effect.Type);
					break;
			}
			if (isNewEpoch)
			{
				epochs.Add((calls, seen + 1));
			}
		}
	}

	/// <summary>
	/// Remembers which variables a call can change.
	/// </summary>
	private void NoteVariables(Effect call)
	{
		if (objectCounts is null)
		{
			return;
		}
		if (unknownUse == int.MaxValue && VariableUse.Find(call.Method!, call.Arguments).IsUnknown)
		{
			unknownUse = calls;
		}
		for (int i = 0; i < call.Arguments.Length; i++)
		{
			if (VariableUse.FindVariable(call.Arguments[i]) is { } variable)
			{
				if (!passed.TryGetValue(variable, out List<(int Call, int Argument)>? list))
				{
					passed.Add(variable, list = []);
				}
				list.Add((calls, i));
			}
		}
	}

	private ulong CountObject(Effect effect)
	{
		if (objectCounts is null)
		{
			return (ulong)(0x10000 + 0x100 * created.Count);
		}
		int count = objectCounts.GetValueOrDefault(effect.Type!);
		objectCounts[effect.Type!] = count + 1;
		return Hash($"object {effect.Kind} {effect.Type} {count}") | 0x100000000;
	}

	private UInt128? FindInput(Term term)
	{
		switch (term.Kind)
		{
			case TermKind.Argument:
				return Choose((ManagedType)term.Tag!, $"argument {term.Value}", isNullAllowed: !nonNull.Contains(term));
			case TermKind.Result:
				return FindResult(term);
			case TermKind.Symbol when CaughtException.IsCaught(term):
				// Which exceptions a method throws is not known, and every one is another object.
				return 0x8000 + (term.Value >> 32) % 1000 * 8;
			case TermKind.Load:
				return IsMissingValue(term) ? UInt128.Zero : Load(term.Arguments[0], term.Arguments[1], Locate(term.Arguments[1]), (ManagedType)term.Tag!);
			case TermKind.Member:
				return GetMember(term.Arguments[0], (int)term.Value, (ManagedType)term.Tag!);
			case TermKind.FieldAddress or TermKind.ElementAddress or TermKind.VariableAddress or TermKind.BoxedValueAddress:
				// Only this body knows the numbers of its variables.
				return Hash(objectCounts is not null && VariableUse.FindVariable(term) is not null ? "variable" : Locate(term)) | 0x100000000;
			case TermKind.StringLiteral or TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle:
				return Hash($"{term.Kind} {term.Tag}") | 0x100000000;
			case TermKind.Runtime when term.Tag is JoinedText text:
				return Hash($"text {text.Describe((v, t) => t is null ? $"{Evaluate(v):x}" : Describe(v, t))}") | 0x100000000;
			case TermKind.ArrayLength:
				ulong array = (ulong)Evaluate(term.Arguments[0]);
				return created.TryGetValue(array, out (ManagedType Type, Term? Length) known) && known.Length is not null
					? Evaluate(known.Length)
					: Hash($"length {array:x}") % 6;
			case TermKind.IsInstance:
				ulong reference = (ulong)Evaluate(term.Arguments[0]);
				ManagedType type = (ManagedType)term.Tag!;
				if (reference == 0)
				{
					return 0;
				}
				if (objectCounts is not null && term.Arguments[0].Type is { Kind: ManagedTypeKind.Reference } declared && model.IsAssignable(declared, type))
				{
					return 1;
				}
				return created.TryGetValue(reference, out (ManagedType Type, Term? Length) exact)
					? model.IsAssignable(exact.Type, type) ? 1u : 0u
					: Hash($"instance {reference:x} {type}") % 2;
			case TermKind.FitsArray:
				return Evaluate(term.Arguments[0]) == UInt128.Zero ? 0 : Hash($"fits {Evaluate(term.Arguments[0]):x} {Evaluate(term.Arguments[1]):x}") % 2;
			case TermKind.IsBoxed:
				ulong box = (ulong)Evaluate(term.Arguments[0]);
				return created.TryGetValue(box, out (ManagedType Type, Term? Length) content)
					? content.Type == term.Tag ? 1u : 0u
					: Hash($"box {box:x} {term.Tag}") % 2;
			default:
				return null;
		}
	}

	/// <summary>
	/// Whether a value is the one of a <see cref="Nullable{T}"/> that has none. That is always zero, and compilers rely on it.
	/// </summary>
	private bool IsMissingValue(Term load)
	{
		return objectCounts is not null
			&& load.Arguments[1] is { Kind: TermKind.FieldAddress, Tag: ManagedField field, Arguments: [Term container] }
			&& NullableParts.IsValue(field)
			&& NullableParts.FindFlag(field.Owner) is { } flag
			&& Load(load.Arguments[0], load.Arguments[1], $"{Locate(container)}.{flag.Name}", model.GetManagedField(field.Owner, flag).Type) == UInt128.Zero;
	}

	/// <summary>
	/// What a place holds in a version of the memory.
	/// </summary>
	/// <param name="memory">The version.</param>
	/// <param name="address">An address in the same variable, if it is in one.</param>
	/// <param name="place">The place.</param>
	/// <param name="type">The type of the value.</param>
	private UInt128 Load(Term memory, Term address, string place, ManagedType type)
	{
		while (memory.Kind is TermKind.MemoryUpdate)
		{
			if (Locate(memory.Arguments[1]) == place)
			{
				return Evaluate(memory.Arguments[2]);
			}
			memory = memory.Arguments[0];
		}
		return Read(address, place, (int)(memory.Value & uint.MaxValue), type);
	}

	private UInt128 FindResult(Term term)
	{
		if (objects.TryGetValue(term, out ulong number))
		{
			return number;
		}
		return Choose((ManagedType)term.Tag!, $"result {term.Value}");
	}

	private UInt128 GetMember(Term structure, int index, ManagedType type)
	{
		if (objectCounts is not null && structure.Type is { IsNullable: true } nullable && layout.GetLeaves(nullable) is { } leaves)
		{
			int flag = NullableParts.GetFlagPosition(nullable, leaves.Length);
			if (index != flag && GetMember(structure, flag, leaves[flag].Type) == UInt128.Zero)
			{
				return UInt128.Zero;
			}
		}
		return Choose(type, $"member {index} of {structure.Kind} {structure.Value}");
	}

	/// <summary>
	/// A value for something, which is often one of the numbers that the code itself mentions. A reference is one of a few objects.
	/// </summary>
	private UInt128 Choose(ManagedType type, string name, bool isNullAllowed = true)
	{
		ulong hash = Hash(name);
		ulong choice = hash >> 8;
		switch (type.Kind)
		{
			case ManagedTypeKind.Reference:
				return isNullAllowed ? choice % 5 * 8 : (choice % 4 + 1) * 8;
			case ManagedTypeKind.ByReference:
				return (choice % 4 + 100) * 8;
			case ManagedTypeKind.Float:
				double number = (hash & 3) == 0 ? choice % 1000 / 8.0 : SpecialNumbers[(int)(choice % (ulong)SpecialNumbers.Length)];
				return type.Width == 32 ? BitConverter.SingleToUInt32Bits((float)number) : BitConverter.DoubleToUInt64Bits(number);
			case ManagedTypeKind.Integer when type.IsBoolean:
				return choice % 2;
			default:
				return (hash & 7) switch
				{
					0 or 1 when !constants.IsEmpty => constants[(int)(choice % (ulong)constants.Length)],
					2 => choice % 20,
					3 or 4 => choice,
					_ => SpecialValues[(int)(choice % (ulong)SpecialValues.Length)],
				};
		}
	}

	/// <summary>
	/// The same number on every run and in every process.
	/// </summary>
	private ulong Hash(string text)
	{
		ulong hash = unchecked(14695981039346656037 ^ (ulong)seed * 0x9E3779B97F4A7C15);
		foreach (char c in text)
		{
			hash = unchecked((hash ^ c) * 1099511628211);
		}
		hash ^= hash >> 29;
		return unchecked(hash * 0xBF58476D1CE4E5B9) >> 8;
	}
}
