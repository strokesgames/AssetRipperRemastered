using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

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
	private int seen;
	private int calls;
	private int decisions;

	/// <summary>
	/// Whether the address of a local or argument was used. What another method does with it is not known exactly.
	/// </summary>
	public bool UsesVariables { get; private set; }

	/// <param name="model">The types.</param>
	/// <param name="layout">The leaves of structures.</param>
	/// <param name="recorder">The effects of the body that runs in this state.</param>
	/// <param name="constants">Numbers that are worth trying, because the bodies compare something with them.</param>
	/// <param name="seed">The number of the state.</param>
	public ConcreteValues(ManagedModel model, ITypeLayout layout, EffectRecorder recorder, ImmutableArray<UInt128> constants, int seed)
	{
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
				UsesVariables = true;
				return $"variable {address.Value}";
			default:
				// Two references to values of different types never lead to the same place.
				return address.Type is { Kind: ManagedTypeKind.ByReference, ElementType: { } element } ? $"reference {Evaluate(address):x} to {element}" : $"reference {Evaluate(address):x}";
		}
	}

	/// <summary>
	/// What a place holds at the start of an epoch.
	/// </summary>
	private UInt128 Read(string place, int epoch, ManagedType type)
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
		return Choose(type, $"memory {version} {place}");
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
					break;
				case EffectKind.ClassInitialization:
					initialized.Add(effect.Type!);
					isNewEpoch = true;
					break;
				case EffectKind.MemoryBarrier:
					isNewEpoch = true;
					break;
				case EffectKind.Allocate or EffectKind.Box or EffectKind.AllocateArray:
					created[(ulong)(0x10000 + 0x100 * created.Count)] = (effect.Result!.Type!, effect.Kind is EffectKind.AllocateArray ? effect.Arguments[0] : null);
					isNewEpoch = effect.Kind is not EffectKind.AllocateArray && effect.Type!.HasStaticConstructor && initialized.Add(effect.Type);
					break;
			}
			if (isNewEpoch)
			{
				epochs.Add((calls, seen + 1));
			}
		}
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
				string place = Locate(term.Arguments[1]);
				Term memory = term.Arguments[0];
				while (memory.Kind is TermKind.MemoryUpdate)
				{
					if (Locate(memory.Arguments[1]) == place)
					{
						return Evaluate(memory.Arguments[2]);
					}
					memory = memory.Arguments[0];
				}
				return Read(place, (int)(memory.Value & uint.MaxValue), (ManagedType)term.Tag!);
			case TermKind.Member:
				return GetMember(term.Arguments[0], (int)term.Value, (ManagedType)term.Tag!);
			case TermKind.FieldAddress or TermKind.ElementAddress or TermKind.VariableAddress or TermKind.BoxedValueAddress:
				return Hash(Locate(term)) | 0x100000000;
			case TermKind.StringLiteral or TermKind.TypeHandle or TermKind.TypeToken or TermKind.MethodHandle or TermKind.FieldHandle:
				return Hash($"{term.Kind} {term.Tag}") | 0x100000000;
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

	private UInt128 FindResult(Term term)
	{
		int position = 0;
		foreach (Effect effect in recorder.Effects)
		{
			if (effect.Kind is EffectKind.Allocate or EffectKind.Box or EffectKind.AllocateArray)
			{
				if (effect.Result == term)
				{
					return (UInt128)(0x10000 + 0x100 * position);
				}
				position++;
			}
		}
		return Choose((ManagedType)term.Tag!, $"result {term.Value}");
	}

	private UInt128 GetMember(Term structure, int index, ManagedType type)
	{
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
