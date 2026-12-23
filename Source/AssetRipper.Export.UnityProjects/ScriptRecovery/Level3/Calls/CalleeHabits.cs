using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// What tells the usual one of several methods with the same code and arguments from the others.
/// </summary>
/// <remarks>
/// All of them do the same, so these rules never decide about what the recovered method does, only about the name that it uses. They are
/// measured against games whose original code is known.
/// </remarks>
internal static class CalleeHabits
{
	private const string ObsoleteAttribute = "ObsoleteAttribute";
	private const string OperatorPrefix = "op_";

	/// <summary>
	/// How deep structures can be inside of each other.
	/// </summary>
	private const int MaximumDepth = 8;

	/// <summary>
	/// Whether a method calls the one that it overrides with its own arguments.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="caller">The method that contains the call.</param>
	/// <param name="method">The method that may be called.</param>
	/// <param name="arguments">What the caller passes.</param>
	public static bool IsSameCallOnBase(ManagedModel model, ManagedMethod caller, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		return HasSameSignature(caller, method, arguments) && VirtualMethods.IsBaseCall(model, caller, method);
	}

	/// <summary>
	/// Whether an override with the same arguments calls the method that its base type overrides in turn. That is what is left of
	/// <c>base.X()</c> if the native compiler has put the method of the base type into the caller.
	/// </summary>
	public static bool IsInlinedCallOnBase(ManagedModel model, ManagedMethod caller, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		return HasSameSignature(caller, method, arguments)
			&& caller.Owner != method.Owner
			&& model.IsAssignable(caller.Owner, method.Owner)
			&& !VirtualMethods.IsBaseCall(model, caller, method);
	}

	private static bool HasSameSignature(ManagedMethod caller, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		return caller.HasThis && method.HasThis && caller.Definition is { IsVirtual: true, IsNewSlot: false } && method.Definition.IsVirtual
			&& caller.Name == method.Name
			&& caller.ReturnType == method.ReturnType
			&& caller.ArgumentTypes.Length == method.ArgumentTypes.Length
			&& caller.ArgumentTypes.Skip(1).SequenceEqual(method.ArgumentTypes.Skip(1))
			&& VirtualMethods.IsThis(caller, arguments[0])
			&& Enumerable.Range(1, arguments.Length - 1).All(i => IsArgument(arguments[i], i));
	}

	/// <summary>
	/// Whether compilers warn about the use of a method.
	/// </summary>
	public static bool IsObsolete(ManagedMethod method)
	{
		return IsMarked(method, a => true);
	}

	/// <summary>
	/// Whether every argument that has a type has the one of the parameter, so that the source needs no cast.
	/// </summary>
	/// <remarks>
	/// Numbers of the same size are the same to the machine, so a method for a <c>TimeSpan</c> can be confused with one for a pointer. An
	/// object of a derived type needs no cast, but if two methods with the same name take it, C# means the one that fits better.
	/// </remarks>
	public static bool HasOwnTypes(ManagedModel model, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		for (int i = method.HasThis ? 1 : 0; i < arguments.Length; i++)
		{
			ManagedType parameter = method.ArgumentTypes[i];
			if (parameter.Kind is ManagedTypeKind.Struct ? !IsStructure(model, parameter, arguments[i]) : !HasType(model, parameter, arguments[i]))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether every place on the stack that is passed by reference has a value for the method, unless the method gives it one first.
	/// </summary>
	/// <param name="site">The call.</param>
	/// <param name="method">The method that may be called.</param>
	/// <param name="arguments">What the caller passes.</param>
	/// <param name="least">How well the values have to fit.</param>
	public static bool FitsPlaces(CallSite site, ManagedMethod method, ImmutableArray<Term> arguments, PlaceFit least)
	{
		for (int i = 0; i < arguments.Length; i++)
		{
			if (site.FitPlace is not null
				&& method.ArgumentTypes[i] is { Kind: ManagedTypeKind.ByReference, ElementType: { } element }
				&& arguments[i].Contains(TermContents.StackAddress)
				&& !ParameterRules.IsAssignedFirst(method, i)
				&& site.FitPlace(arguments[i], element) < least)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether a method is the operator for what another method of the same type does under a name.
	/// </summary>
	/// <remarks>
	/// Design guidelines ask for such a method for every operator, for example <c>Equals</c> for <c>==</c>.
	/// </remarks>
	public static bool IsOperatorFor(ManagedMethod method, ManagedMethod named)
	{
		return method.IsStatic && named.IsStatic && method.Owner == named.Owner
			&& method.Name.StartsWith(OperatorPrefix, StringComparison.Ordinal) && !named.Name.StartsWith(OperatorPrefix, StringComparison.Ordinal)
			&& method.ReturnType == named.ReturnType
			&& method.ArgumentTypes.SequenceEqual(named.ArgumentTypes);
	}

	/// <summary>
	/// Whether compilers refuse the use of a method: <c>[Obsolete("...", true)]</c>. Only code that is obsolete itself may use it, see
	/// <see cref="IsInObsoleteCode"/>.
	/// </summary>
	public static bool IsForbidden(ManagedMethod method)
	{
		return IsMarked(method, a => a.Signature is { FixedArguments: [_, { Element: true }] });
	}

	/// <summary>
	/// Whether a method or a type around it is obsolete. Compilers say nothing about what it uses then.
	/// </summary>
	public static bool IsInObsoleteCode(ManagedMethod method)
	{
		if (IsObsolete(method))
		{
			return true;
		}
		for (TypeDefinition? type = method.Definition.DeclaringType; type is not null; type = type.DeclaringType)
		{
			if (HasObsoleteAttribute(type, a => true))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a method or the property that it belongs to has a certain attribute.
	/// </summary>
	private static bool IsMarked(ManagedMethod method, Predicate<CustomAttribute> isWanted)
	{
		return HasObsoleteAttribute(method.Definition, isWanted)
			|| method.Definition.DeclaringType!.Properties.Any(p => (p.GetMethod == method.Definition || p.SetMethod == method.Definition) && HasObsoleteAttribute(p, isWanted));
	}

	private static bool HasObsoleteAttribute(IHasCustomAttribute member, Predicate<CustomAttribute> isWanted)
	{
		foreach (CustomAttribute attribute in member.CustomAttributes)
		{
			if (attribute.Constructor?.DeclaringType is { Namespace.Value: "System", Name.Value: ObsoleteAttribute } && isWanted(attribute))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Whether a term is an argument of the caller. A small number can be widened.
	/// </summary>
	private static bool IsArgument(Term term, int index)
	{
		while (term.Kind is TermKind.ZeroExtend or TermKind.SignExtend or TermKind.Extract)
		{
			term = term.Arguments[0];
		}
		return term.Kind is TermKind.Argument && term.Value == (UInt128)index;
	}

	private static bool HasType(ManagedModel model, ManagedType parameter, Term argument)
	{
		// A reference always fits, because the resolver has compared the types already.
		return argument.IsConstant || parameter.Kind is not ManagedTypeKind.Integer || StaticTypes.Find(model, argument) is not { } type || type == parameter;
	}

	/// <summary>
	/// Whether the parts of a structure come from a structure of that type or from a computation.
	/// </summary>
	private static bool IsStructure(ManagedModel model, ManagedType structure, Term argument)
	{
		if (argument.Kind is not TermKind.Aggregate)
		{
			return true;
		}
		foreach (Term leaf in argument.Arguments)
		{
			Term value = leaf.Kind is TermKind.ZeroExtend ? leaf.Arguments[0] : leaf;
			bool isOther = value.Kind switch
			{
				TermKind.Load => !IsInStructure(structure, value.Arguments[1]),
				TermKind.Argument or TermKind.Result => value.Type is { } type && type != structure,
				TermKind.Member => value.Arguments[0].Type is { } owner && !HasInside(model, owner, structure, 0),
				_ => false,
			};
			if (isOther)
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// Whether a structure is one of a type or has one inside.
	/// </summary>
	private static bool HasInside(ManagedModel model, ManagedType structure, ManagedType wanted, int depth)
	{
		return structure == wanted
			|| (depth < MaximumDepth && structure is { Kind: ManagedTypeKind.Struct, Definition: { } definition }
				&& definition.Fields.Any(f => !f.IsStatic && HasInside(model, model.GetManagedField(structure, f).Type, wanted, depth + 1)));
	}

	/// <summary>
	/// Whether an address is that of a structure of a type or of a part of one.
	/// </summary>
	private static bool IsInStructure(ManagedType structure, Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Tag: ManagedField field })
		{
			if (field.Type == structure || field.Owner == structure)
			{
				return true;
			}
			if (address.Arguments.IsEmpty)
			{
				return false;
			}
			address = address.Arguments[0];
		}
		// Nothing is known about elements of arrays and variables.
		return address.Kind is TermKind.ElementAddress or TermKind.VariableAddress;
	}
}
