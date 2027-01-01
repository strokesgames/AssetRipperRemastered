using AsmResolver;
using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The meaning of the calls between which a compiler can choose for the same source.
/// </summary>
/// <param name="model">The types.</param>
/// <param name="decide">Whether a condition holds on the path.</param>
internal sealed class KnownCalls(ManagedModel model, Func<Term, bool> decide)
{
	private const string ToStringMethod = nameof(ToString);

	/// <summary>
	/// Does what a call does.
	/// </summary>
	/// <param name="context">What the path is evaluated with.</param>
	/// <param name="index">The index of the call.</param>
	/// <param name="method">The method.</param>
	/// <param name="arguments">The IL arguments.</param>
	/// <returns>How the method ends, or null if it is a call like any other.</returns>
	public IlExit? Evaluate(IlContext context, int index, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (method.Owner == model.ObjectType)
		{
			return method.IsInstanceConstructor ? new IlExit(IlExitKind.Return, null, index) : null;
		}
		if (method.Owner == model.StringType)
		{
			return Join(context, index, method, arguments) is { } text ? new IlExit(IlExitKind.Return, text, index) : null;
		}
		if (method.Name == ToStringMethod && method.HasThis && arguments.Length == 1 && FindValue(context, method, arguments[0]) is { } value)
		{
			return new IlExit(IlExitKind.Return, value, index);
		}
		if (FindEnter(model, method) is { } enter)
		{
			// The variable stays false if the call throws.
			context.Recorder.Call(index, enter, [arguments[0]]);
			context.Memory.Store(index, arguments[1], method.ArgumentTypes[1].ElementType!, context.Terms.Constant(UInt128.One, method.ArgumentTypes[1].ElementType!.Width));
			return new IlExit(IlExitKind.Return, null, index);
		}
		if (IsNativeInteger(method.Owner))
		{
			return EvaluateNativeInteger(context, index, method, arguments);
		}
		if (IsCreation(method) && arguments.IsEmpty)
		{
			return CreateObject(context, index, method.GenericArguments[0]) is { } created ? new IlExit(IlExitKind.Return, created, index) : null;
		}
		if (method is { Name: nameof(Array.Empty), GenericArguments: [{ } element] } && method.Owner == model.ArrayType)
		{
			return new IlExit(IlExitKind.Return, context.Recorder.AllocateArray(index, model.GetArrayType(element), context.Terms.Constant(UInt128.Zero, 32)), index);
		}
		if (method is { Name: "InitializeArray", Owner.Definition: { Namespace.Value: "System.Runtime.CompilerServices", Name.Value: "RuntimeHelpers" } } && FillArray(context, index, arguments))
		{
			return new IlExit(IlExitKind.Return, null, index);
		}
		if (IsConstantProperty(method) && context.Recorder.Effects.LastOrDefault(e => e.Kind is EffectKind.Call && e.Method == method && e.Arguments.SequenceEqual(arguments)) is { } earlier)
		{
			return new IlExit(IlExitKind.Return, earlier.Result, index);
		}
		return null;
	}

	/// <summary>
	/// Whether a property of the engine always has the same value for the same object. The source can ask for it once or twice, for example
	/// with <c>gameObject.name += "x"</c> in place of <c>gameObject.name = gameObject.name + "x"</c>.
	/// </summary>
	private static bool IsConstantProperty(ManagedMethod method)
	{
		return method is { Name: "get_gameObject" or "get_transform", Owner.Definition: { Namespace.Value: "UnityEngine", Name.Value: "Component" or "GameObject" } };
	}

	/// <summary>
	/// The method that a call through an interface reaches if the object is one that the path has just created, or if it is the own one and no
	/// type can derive from its type.
	/// </summary>
	public ManagedMethod? FindTarget(IlContext context, ManagedMethod method, Term receiver)
	{
		if (!method.GenericArguments.IsEmpty || method.Owner.Definition is not { IsInterface: true })
		{
			return null;
		}
		if (receiver is { Kind: TermKind.Argument, Type: { Kind: ManagedTypeKind.Reference, Definition.IsSealed: true } own } && receiver.Value == UInt128.Zero)
		{
			return DeclarationComparison.FindImplementation(model, method, own);
		}
		if (receiver.Kind is not TermKind.Result || context.Recorder.Effects.FirstOrDefault(e => e.Kind is EffectKind.Allocate && e.Result == receiver)?.Type is not { } type)
		{
			return null;
		}
		ManagedMethod[] found = [.. (type.Definition?.Methods ?? []).Where(m => m is { IsPublic: true, IsVirtual: true, GenericParameters.Count: 0 } && m.Name == method.Definition.Name && m.Parameters.Count == method.Definition.Parameters.Count)
			.Select(m => model.GetManagedMethod(type, m, [])).Where(m => m.ReturnType == method.ReturnType && m.ArgumentTypes.AsSpan()[1..].SequenceEqual(method.ArgumentTypes.AsSpan()[1..]))];
		return found is [ManagedMethod only] ? only : null;
	}

	/// <summary>
	/// Stores the elements of an array, whose values are the data of a field. A compiler does that for longer arrays, and another one stores
	/// each element.
	/// </summary>
	private static bool FillArray(IlContext context, int index, ImmutableArray<Term> arguments)
	{
		const int MaximumLength = 64;
		if (arguments is not [{ Kind: TermKind.Result, Type.ElementType: { Kind: ManagedTypeKind.Integer or ManagedTypeKind.Float } element } array, { Kind: TermKind.Aggregate, Arguments: [{ Tag: ManagedField field }] }]
			|| field.Definition.FieldRva is not IReadableSegment segment
			|| context.Recorder.Effects.FirstOrDefault(e => e.Kind is EffectKind.AllocateArray && e.Result == array)?.Arguments[0] is not { IsConstant: true } length
			|| length.Value > (UInt128)MaximumLength)
		{
			return false;
		}
		int size = element.Width / 8;
		byte[] data = segment.ToArray();
		int count = (int)length.Value;
		if (size == 0 || data.Length < count * size)
		{
			return false;
		}
		for (int i = 0; i < count; i++)
		{
			UInt128 value = UInt128.Zero;
			for (int j = size - 1; j >= 0; j--)
			{
				value = value << 8 | data[i * size + j];
			}
			context.Memory.Store(index, context.Terms.ElementAddress(array, context.Terms.Constant((UInt128)i, 32), element), element, context.Terms.Constant(value, element.Width));
		}
		return true;
	}

	/// <summary>
	/// The value that a constructor of a structure makes, or null if it is a call like any other.
	/// </summary>
	public Term? Construct(TermFactory terms, ManagedMethod constructor, ImmutableArray<Term> arguments)
	{
		return IsNativeInteger(constructor.Owner) && arguments is [Term only] ? Widen(terms, constructor.Owner, only) : null;
	}

	/// <summary>
	/// The object that a compiler makes for <c>new T()</c> if it does not take the type for granted.
	/// </summary>
	private Term? CreateObject(IlContext context, int index, ManagedType type)
	{
		ManagedMethod? constructor = FindConstructor(model, type);
		if (type.Kind is not ManagedTypeKind.Reference)
		{
			return constructor is null && type is { Parameter: null, ElementType: null } ? context.Memory.GetZero(type) : null;
		}
		if (constructor is null)
		{
			return null;
		}
		Term result = context.Recorder.Allocate(index, type);
		context.Recorder.Call(index, constructor, [result]);
		return result;
	}

	/// <summary>
	/// The older method that a compiler uses for <c>lock</c>, or null if a method is not the newer one, <see cref="Monitor.Enter(object, ref bool)"/>.
	/// </summary>
	public static ManagedMethod? FindEnter(ManagedModel model, ManagedMethod method)
	{
		return method is { Name: nameof(Monitor.Enter), Definition.Parameters.Count: 2, Owner.Definition: { Namespace.Value: "System.Threading", Name.Value: nameof(Monitor) } monitor }
			&& monitor.Methods.FirstOrDefault(m => m.Name == nameof(Monitor.Enter) && m.Parameters.Count == 1) is { } enter
			? model.GetManagedMethod(method.Owner, enter, [])
			: null;
	}

	/// <summary>
	/// The constructor that <see cref="Activator.CreateInstance{T}"/> calls, or null if the method is another one or the type is not known.
	/// </summary>
	public static ManagedMethod? FindConstructor(ManagedModel model, ManagedMethod method)
	{
		return IsCreation(method) && method.Definition.Parameters.Count == 0 ? FindConstructor(model, method.GenericArguments[0]) : null;
	}

	private static ManagedMethod? FindConstructor(ManagedModel model, ManagedType type)
	{
		return type is { Parameter: null, ElementType: null, Definition: { IsAbstract: false } definition }
			&& definition.Methods.FirstOrDefault(m => m is { IsConstructor: true, IsStatic: false, Parameters.Count: 0 }) is { } constructor
			? model.GetManagedMethod(type, constructor, [])
			: null;
	}

	private static bool IsCreation(ManagedMethod method)
	{
		return method is { Name: nameof(Activator.CreateInstance), GenericArguments: [_] } && method.Owner.Definition is { Namespace.Value: "System", Name.Value: nameof(Activator) };
	}

	/// <summary>
	/// The text that a method of <see cref="string"/> puts together, or null if it does something else.
	/// </summary>
	private Term? Join(IlContext context, int index, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		if (method.HasThis || method.Name is not (nameof(string.Concat) or nameof(string.Format)) || !method.GenericArguments.IsEmpty)
		{
			return null;
		}
		bool hasFormat = method.Name is nameof(string.Format);
		if (hasFormat && method.ArgumentTypes[0] != model.StringType)
		{
			return null;
		}
		ImmutableArray<Term>? values = hasFormat ? arguments[1..] : arguments;
		ManagedType last = method.ArgumentTypes[^1];
		if (last.IsArray)
		{
			values = FindElements(context, arguments[^1]);
		}
		else if (last.Kind is not ManagedTypeKind.Reference || (last != model.StringType && last != model.ObjectType))
		{
			return null;
		}
		return values is null ? null
			: hasFormat ? Format(context, arguments[0], values.Value)
			: Concatenate(context, index, values.Value);
	}

	private Term? Format(IlContext context, Term format, ImmutableArray<Term> values)
	{
		if (format is not { Kind: TermKind.StringLiteral, Tag: string text } || FormatString.Parse(text) is not { } places)
		{
			return null;
		}
		List<TextPart> parts = [];
		foreach ((string? literal, int number, string suffix) in places)
		{
			if (literal is not null)
			{
				parts.Add(new TextPart(literal, null, null, ""));
				continue;
			}
			if (number >= values.Length)
			{
				return null;
			}
			Term value = values[number];
			if (JoinedText.IsText(model, value))
			{
				// Only the width counts for a text.
				parts.Add(new TextPart(null, value, suffix.StartsWith(',') ? model.StringType : null, suffix.StartsWith(',') ? suffix : ""));
			}
			else if (FindBox(context, value) is { } box)
			{
				parts.Add(TextPart.Create(box.Arguments[0], box.Type!, suffix));
			}
			else
			{
				// The object decides about its text, which can be any code.
				return null;
			}
		}
		return JoinedText.Create(context.Terms, parts);
	}

	private Term? Concatenate(IlContext context, int index, ImmutableArray<Term> values)
	{
		if (values.Any(v => !JoinedText.IsText(model, v) && FindBox(context, v) is null && v.Type is not { Kind: ManagedTypeKind.Reference }))
		{
			return null;
		}
		List<TextPart> parts = [];
		foreach (Term value in values)
		{
			if (JoinedText.IsText(model, value))
			{
				parts.Add(new TextPart(null, value, null, ""));
			}
			else if (FindBox(context, value) is { } box)
			{
				parts.Add(TextPart.Create(box.Arguments[0], box.Type!, ""));
			}
			else if (!decide.Invoke(context.Terms.IsZero(value)))
			{
				parts.Add(new TextPart(null, context.Recorder.VirtualCall(index, ObjectToString, [value]), null, ""));
			}
		}
		return JoinedText.Create(context.Terms, parts);
	}

	/// <summary>
	/// The text of a value of a structure, a number or an enumeration, or null if the object can be anything.
	/// </summary>
	private Term? FindValue(IlContext context, ManagedMethod method, Term target)
	{
		if (method.Owner.Kind is not ManagedTypeKind.Reference)
		{
			return JoinedText.Create(context.Terms, [TextPart.Create(context.Memory.Load(target, method.Owner), method.Owner, "")]);
		}
		return FindBox(context, target) is { } box ? JoinedText.Create(context.Terms, [TextPart.Create(box.Arguments[0], box.Type!, "")]) : null;
	}

	private ManagedMethod ObjectToString => model.GetManagedMethod(model.ObjectType.Definition!.Methods.First(m => m.Name == ToStringMethod && !m.IsStatic && m.Parameters.Count == 0));

	private static Effect? FindBox(IlContext context, Term value)
	{
		return value.Kind is TermKind.Result ? context.Recorder.Effects.FirstOrDefault(e => e.Kind is EffectKind.Box && e.Result == value) : null;
	}

	/// <summary>
	/// The elements of an array that was only made for a call, or null if anything else could have changed it.
	/// </summary>
	private static ImmutableArray<Term>? FindElements(IlContext context, Term array)
	{
		IReadOnlyList<Effect> effects = context.Recorder.Effects;
		int start = effects.Count - 1;
		while (start >= 0 && (effects[start].Kind is not EffectKind.AllocateArray || effects[start].Result != array))
		{
			start--;
		}
		if (start < 0 || !effects[start].Arguments[0].IsConstant || effects[start].Arguments[0].Value > (UInt128)1000)
		{
			return null;
		}
		Term[] result = [.. Enumerable.Repeat(context.Terms.Null(), (int)effects[start].Arguments[0].Value)];
		foreach (Effect effect in effects.Skip(start + 1))
		{
			if (effect.Kind is EffectKind.Store && effect.Arguments[0] is { Kind: TermKind.ElementAddress } address && address.Arguments[0] == array)
			{
				if (!address.Arguments[1].IsConstant || address.Arguments[1].Value >= (UInt128)result.Length)
				{
					return null;
				}
				result[(int)address.Arguments[1].Value] = effect.Arguments[1];
			}
			else if (effect.Kind is not EffectKind.ThrowIf && effect.Arguments.Contains(array))
			{
				return null;
			}
		}
		return ImmutableArray.Create(result);
	}

	private static bool IsNativeInteger(ManagedType type)
	{
		return type is { Kind: ManagedTypeKind.Integer, Definition: { Namespace.Value: "System", Name.Value: nameof(IntPtr) or nameof(UIntPtr) } };
	}

	private static Term Widen(TermFactory terms, ManagedType type, Term value)
	{
		return value.Width == 64 ? value : type.IsSigned ? terms.SignExtend(value, 64) : terms.ZeroExtend(value, 64);
	}

	/// <summary>
	/// The class library does these operations on a field with a pointer, and a compiler does them on the number.
	/// </summary>
	private static IlExit? EvaluateNativeInteger(IlContext context, int index, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		TermFactory terms = context.Terms;
		if (method.IsInstanceConstructor && arguments.Length == 2)
		{
			context.Memory.Store(index, arguments[0], method.Owner, Widen(terms, method.Owner, arguments[1]));
			return new IlExit(IlExitKind.Return, null, index);
		}
		Term? result = method.Name switch
		{
			"op_Explicit" when arguments is [Term only] => Convert(only, method.ReturnType.Width),
			"op_Equality" when arguments is [Term a, Term b] => terms.ZeroExtend(terms.Equal(a, b), 8),
			"op_Inequality" when arguments is [Term a, Term b] => terms.ZeroExtend(terms.Not(terms.Equal(a, b)), 8),
			nameof(IntPtr.ToInt64) or nameof(IntPtr.ToInt32) or nameof(IntPtr.ToPointer) or nameof(UIntPtr.ToUInt64) or nameof(UIntPtr.ToUInt32) when method.HasThis && arguments is [Term address]
				=> Convert(context.Memory.Load(address, method.Owner), method.ReturnType.Width),
			"get_Size" when arguments.IsEmpty => terms.Constant(8, 32),
			_ => null,
		};
		return result is null ? null : new IlExit(IlExitKind.Return, result, index);

		Term Convert(Term value, int width)
		{
			return width < value.Width ? terms.Truncate(value, width) : Widen(terms, method.Owner, value);
		}
	}
}
