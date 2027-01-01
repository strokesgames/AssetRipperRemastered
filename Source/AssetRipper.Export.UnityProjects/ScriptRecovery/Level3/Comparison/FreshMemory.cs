using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Leaves out what does nothing because the memory is new: an object in its constructor, the static fields of a type in its static
/// constructor, and an array.
/// </summary>
/// <remarks>
/// <para>
/// A compiler leaves out the store of a zero to a field if the source has it where the field is declared, and to an element of a new array.
/// It also knows that the index is in the array.
/// </para>
/// <para>
/// The decompiler writes the first stores of a constructor where the fields are declared, also if they come after the call of the base
/// constructor. In C# they happen before it then. The base constructor does not know the fields, so that only matters if it calls a
/// method of the object, see <see cref="KeepsToItself"/>. The stores are moved behind the call here, and if it matters, their number tells
/// whether the two bodies differ in that.
/// </para>
/// </remarks>
internal static class FreshMemory
{
	/// <summary>
	/// The effects without those that do nothing.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="effects">The effects of a path.</param>
	/// <param name="isConstructor">Whether the fields of the type are new.</param>
	/// <param name="terms">The factory of the path, or null if the path runs in one particular state, which knows the length of each array.</param>
	/// <param name="isZero">Whether a value is zero.</param>
	/// <param name="early">The number of stores whose place is only the same if the base constructor does not look at the fields. Zero if it cannot do that.</param>
	public static List<Effect> Simplify(ManagedMethod method, IReadOnlyList<Effect> effects, bool isConstructor, TermFactory? terms, Predicate<Term> isZero, out int early)
	{
		List<Effect> output = [];
		List<Effect> waiting = [];
		WrittenPlaces written = new();
		Dictionary<Term, UInt128?> arrays = [];
		bool isFresh = isConstructor;
		bool isBeforeBase = isConstructor && !method.IsStatic;
		early = 0;
		ManagedMethod? baseConstructor = null;
		foreach (Effect effect in effects)
		{
			switch (effect.Kind)
			{
				case EffectKind.AllocateArray:
					arrays.Add(effect.Result!, effect.Arguments[0].IsConstant ? effect.Arguments[0].Value : null);
					break;
				case EffectKind.ThrowIf when terms is not null && IsImpossible(terms, effect.Arguments[0], arrays):
					continue;
				case EffectKind.Store:
					bool isOwn = isFresh && IsOwn(method, effect.Arguments[0]);
					if (isOwn || (FindElement(effect.Arguments[0]) is { } element && arrays.ContainsKey(element.Arguments[0])))
					{
						if (isZero.Invoke(effect.Arguments[1]) && !written.MayContain(effect.Arguments[0]))
						{
							early += isOwn && baseConstructor is not null ? 1 : 0;
							continue;
						}
						written.Add(effect.Arguments[0]);
					}
					// Whoever finds the object there can change its fields.
					isFresh &= Leave(effect.Arguments[1]);
					if (isOwn && isBeforeBase)
					{
						waiting.Add(effect);
						continue;
					}
					break;
				case EffectKind.Call or EffectKind.VirtualCall:
					bool isConstructorOfThis = isBeforeBase && effect.Method!.IsInstanceConstructor && IsThis(effect.Arguments[0]);
					if (isConstructorOfThis && effect.Method!.Owner != method.Owner)
					{
						isBeforeBase = false;
						baseConstructor = effect.Method;
						early += waiting.Count;
						output.Add(effect);
						output.AddRange(waiting);
						waiting.Clear();
						continue;
					}
					bool isLeft = method.IsStatic && effect.Method!.Owner == method.Owner;
					foreach (Term argument in effect.Arguments)
					{
						isLeft |= !Leave(argument);
					}
					if (isLeft)
					{
						isFresh = false;
						isBeforeBase = false;
						output.AddRange(waiting);
						waiting.Clear();
					}
					break;
			}
			output.Add(effect);
		}
		output.AddRange(waiting);
		if (early > 0 && baseConstructor is not null && KeepsToItself(baseConstructor.Definition))
		{
			early = 0;
		}
		return output;

		// Somebody else gets a value and can change what it leads to from now on. That is false if it leads to the new object or static fields.
		bool Leave(Term value)
		{
			if (value.Kind is TermKind.Aggregate or TermKind.IfThenElse)
			{
				return value.Arguments.Aggregate(true, (isSafe, a) => Leave(a) && isSafe);
			}
			Term place = value;
			while (place is { Kind: TermKind.FieldAddress or TermKind.ElementAddress, Arguments.IsEmpty: false })
			{
				place = place.Arguments[0];
			}
			arrays.Remove(place);
			return method.IsStatic ? place is not { Kind: TermKind.FieldAddress, Tag: ManagedField field } || field.Owner != method.Owner : !IsThis(place);
		}
	}

	/// <summary>
	/// Whether a constructor calls no code that could know the types derived from its own.
	/// </summary>
	/// <remarks>
	/// It can call other constructors like it, native code, which does not know any field, and constructors that get nothing from it.
	/// </remarks>
	private static bool KeepsToItself(MethodDefinition constructor)
	{
		if (constructor.CilMethodBody is not { } body)
		{
			return true;
		}
		foreach (CilInstruction instruction in body.Instructions)
		{
			if (instruction.OpCode.Code is CilCode.Calli)
			{
				return false;
			}
			if (instruction.Operand is not IMethodDescriptor operand || instruction.OpCode.Code is CilCode.Ldftn)
			{
				continue;
			}
			if (!operand.TryResolve(constructor.DeclaringModule?.RuntimeContext, out MethodDefinition? called))
			{
				return false;
			}
			bool isHarmless = instruction.OpCode.Code is CilCode.Newobj ? called.Parameters.Count == 0
				: called.IsConstructor ? KeepsToItself(called)
				: called is { CilMethodBody: null, IsVirtual: false };
			if (!isHarmless)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The address of the element that an address is in, or null.
	/// </summary>
	private static Term? FindElement(Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Arguments: [Term container] })
		{
			address = container;
		}
		return address.Kind is TermKind.ElementAddress ? address : null;
	}

	private static bool IsThis(Term term)
	{
		return term.Kind is TermKind.Argument && term.Value == UInt128.Zero;
	}

	/// <summary>
	/// Whether an address is that of a field that the type declares itself.
	/// </summary>
	private static bool IsOwn(ManagedMethod method, Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Tag: ManagedField field })
		{
			if (field.Owner == method.Owner && (address.Arguments.IsEmpty ? method.IsStatic : !method.IsStatic && IsThis(address.Arguments[0])))
			{
				return true;
			}
			if (address.Arguments.IsEmpty)
			{
				return false;
			}
			address = address.Arguments[0];
		}
		return false;
	}

	/// <summary>
	/// Whether a condition about an array with a known length never holds.
	/// </summary>
	private static bool IsImpossible(TermFactory terms, Term condition, Dictionary<Term, UInt128?> arrays)
	{
		if (HiddenObjects.FindLength(condition, 0) is not { } length || arrays.GetValueOrDefault(length.Arguments[0]) is not { } known)
		{
			return false;
		}
		Dictionary<Term, Term> values = [];
		values.Add(length, terms.Constant(known, length.Width));
		return terms.Substitute(condition, values).IsZero;
	}
}
