using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// What C# allows in a method, and what the IL instructions for members do besides reading, storing and calling.
/// </summary>
internal sealed class EmissionRules
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ManagedMethod method;
	private readonly StructureConstructors? constructors;

	/// <summary>
	/// Whether the method is a constructor of a class.
	/// </summary>
	public bool IsInConstructor => method.IsInstanceConstructor && method.Owner.Kind is ManagedTypeKind.Reference;

	/// <summary>
	/// Creates the rules for one method.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="access">Which members the method can name.</param>
	/// <param name="method">The method whose body is written.</param>
	/// <param name="constructors">Finds constructors of structures, or null if structures are only filled field by field.</param>
	public EmissionRules(ManagedModel model, IAccessRules access, ManagedMethod method, StructureConstructors? constructors = null)
	{
		this.constructors = constructors;
		this.model = model;
		this.access = access;
		this.method = method;
	}

	/// <summary>
	/// The class that reading, writing or taking the address of a field initializes first, or null.
	/// </summary>
	public ManagedType? GetInitializedClass(ManagedField field)
	{
		return field.IsStatic ? GetInitializedClass(field.Owner) : null;
	}

	/// <summary>
	/// The class that calling a method initializes first, or null.
	/// </summary>
	/// <remarks>
	/// IL2CPP does this before it calls a static method, a method of a structure or the constructor of a base type. Creating an object
	/// is not such a call: the function that allocates the memory initializes the class.
	/// </remarks>
	public ManagedType? GetInitializedClass(ManagedMethod callee)
	{
		return callee.IsStatic || callee.IsInstanceConstructor || callee.Owner.Kind is not ManagedTypeKind.Reference ? GetInitializedClass(callee.Owner) : null;
	}

	/// <summary>
	/// Checks that the source can declare a variable of a type.
	/// </summary>
	public void CheckVariable(ManagedType type)
	{
		if (!access.CanAccess(method, type))
		{
			throw new StubException(StubReason.InaccessibleMember, type.ToString());
		}
	}

	/// <summary>
	/// Whether the source can use a field, through its property if it has one.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="receiver">The static type of the object, or null for a static field.</param>
	/// <param name="isWritten">Whether the field is written and not read.</param>
	/// <param name="container">The object, the address of the structure, or null for a static field.</param>
	public bool CanUse(ManagedField field, ManagedType? receiver, bool isWritten, Term? container)
	{
		if (isWritten)
		{
			bool isConstructing = method.Owner == field.Owner
				&& method.Definition.IsConstructor
				&& (container is null ? method.IsStatic : VirtualMethods.IsThis(method, container));
			if (isConstructing && AutoProperties.Find(field.Definition) is not null)
			{
				return true;
			}
			if (field.Definition.IsInitOnly && !isConstructing)
			{
				return false;
			}
		}
		return FindAccessor(field, isWritten) is { } accessor
			? CanUse(accessor, receiver)
			: access.CanAccess(method, field, receiver) && !access.IsCompilerGenerated(method, field);
	}

	/// <summary>
	/// Whether the source can name a method.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="receiver">The static type of the object, or null for a static method.</param>
	public bool CanUse(ManagedMethod callee, ManagedType? receiver)
	{
		return access.CanAccess(method, callee, receiver) && !access.IsCompilerGenerated(method, callee);
	}

	/// <summary>
	/// Whether the source can call a method directly.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="receiver">The object, or null for a static method.</param>
	public bool CanCall(ManagedMethod callee, Term? receiver)
	{
		try
		{
			CheckCall(callee, receiver is null ? null : StaticTypes.Find(model, receiver) ?? callee.Owner);
			GetCallInstruction(callee, receiver);
			return true;
		}
		catch (StubException)
		{
			return false;
		}
	}

	/// <summary>
	/// Whether the arguments of a call can be objects where the method wants objects. A number that looks like one cannot.
	/// </summary>
	public bool CanPass(ManagedMethod callee, ImmutableArray<Term> arguments)
	{
		for (int i = 0; i < arguments.Length; i++)
		{
			bool isObject = callee.ArgumentTypes[i].Kind is ManagedTypeKind.Reference;
			if (isObject && !arguments[i].IsZero && arguments[i].Kind is not TermKind.StringLiteral && StaticTypes.Find(model, arguments[i]) is { Kind: not ManagedTypeKind.Reference })
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The constructor calls that the source could have for a structure, the best one first.
	/// </summary>
	public IEnumerable<(ManagedMethod Constructor, ImmutableArray<Term> Arguments)> FindConstructors(TermFactory terms, ITypeLayout types, Term structure, ManagedType type)
	{
		return constructors?.Find(method, terms, types, structure, type) ?? [];
	}

	/// <summary>
	/// The operator calls that make a structure.
	/// </summary>
	/// <inheritdoc cref="StructureOperators.Find"/>
	public IEnumerable<(ManagedMethod Operator, ImmutableArray<Term> Arguments)> FindOperators(TermFactory terms, Term structure, ManagedType type, Predicate<Term> isNatural)
	{
		return constructors?.Operators.Find(method, terms, structure, type, isNatural) ?? [];
	}

	/// <summary>
	/// Whether the source has the code that creates an object for the states of an iterator, which is the iterator itself or the class.
	/// </summary>
	/// <remarks>
	/// The code of the iterator is in the class as well, but where it starts itself again, it has called the method like everybody else.
	/// </remarks>
	public bool CanCreate(ManagedType states)
	{
		return !(method.Definition is { Name.Value: "MoveNext", DeclaringType: { } own } && SourceNames.IsStateMachine(own))
			&& states.Definition!.Methods.Any(m => m.IsConstructor && !m.IsStatic && !access.IsCompilerGenerated(method, model.GetManagedMethod(states, m, [])));
	}

	/// <summary>
	/// The type that the source knows of a value, or null.
	/// </summary>
	public ManagedType? FindStaticType(Term value)
	{
		return StaticTypes.Find(model, value);
	}

	/// <summary>
	/// Whether the source can create an object with a constructor.
	/// </summary>
	public bool CanConstruct(ManagedMethod constructor)
	{
		return CanUse(constructor, constructor.Owner);
	}

	/// <summary>
	/// The accessor of an auto-property that the source has to use in place of its field, or null if the method uses the field itself.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="isWritten">Whether the field is written and not read.</param>
	public ManagedMethod? FindAccessor(ManagedField field, bool isWritten)
	{
		return access.IsCompilerGenerated(method, field)
			&& !(isWritten && AutoProperties.IsAssignedDirectly(method, field, false))
			&& AutoProperties.FindAccessor(field.Definition, isWritten) is { } accessor
			? model.GetManagedMethod(field.Owner, accessor, [])
			: null;
	}

	/// <summary>
	/// Whether the source can read a field.
	/// </summary>
	/// <inheritdoc cref="CheckRead"/>
	public bool CanRead(ManagedField field, ManagedType? receiver)
	{
		return !access.IsCompilerGenerated(method, field) && access.CanAccess(method, field, receiver);
	}

	/// <summary>
	/// Checks that the source can read a field.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="receiver">The static type of the object, or null for a static field.</param>
	public void CheckRead(ManagedField field, ManagedType? receiver)
	{
		if (access.IsCompilerGenerated(method, field))
		{
			throw new StubException(StubReason.CompilerGeneratedMember, field.ToString());
		}
		if (!access.CanAccess(method, field, receiver))
		{
			throw new StubException(StubReason.InaccessibleMember, field.ToString());
		}
	}

	/// <summary>
	/// Checks that the source can assign to a field, or to a field of the structure in it.
	/// </summary>
	/// <param name="field">The field.</param>
	/// <param name="container">The object, the address of the structure, or null for a static field.</param>
	/// <param name="receiver">The static type of the object, or null for a static field.</param>
	/// <param name="isInitializer">Whether the value comes from where the field or its property is declared.</param>
	public void CheckWrite(ManagedField field, Term? container, ManagedType? receiver, bool isInitializer = false)
	{
		bool isConstructing = method.Owner == field.Owner
			&& method.Definition.IsConstructor
			&& (container is null ? method.IsStatic : VirtualMethods.IsThis(method, container));
		if (!isConstructing || !AutoProperties.IsAssignedDirectly(method, field, isInitializer))
		{
			CheckRead(field, receiver);
		}
		if (field.Definition.IsInitOnly && !isConstructing)
		{
			throw new StubException(StubReason.InaccessibleMember, $"{field} is read-only");
		}
	}

	/// <summary>
	/// Checks that the source can assign to the location behind a by-reference.
	/// </summary>
	public void CheckWrite(Term byReference)
	{
		if (!method.IsInstanceConstructor && ReadOnlyLocations.IsIn(method, byReference))
		{
			throw new StubException(StubReason.InaccessibleMember, $"{byReference} is read-only");
		}
	}

	/// <summary>
	/// Checks that the source can call a method, or create an object with a constructor.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="receiver">The static type of <c>this</c>, or null for a static method.</param>
	public void CheckCall(ManagedMethod callee, ManagedType? receiver)
	{
		if (callee.Owner.HasGenericParameters || callee.GenericArguments.Any(a => a.HasGenericParameters))
		{
			throw new StubException(StubReason.GenericCode, callee.ToString());
		}
		if (access.IsCompilerGenerated(method, callee))
		{
			throw new StubException(StubReason.CompilerGeneratedMember, callee.ToString());
		}
		if (!access.CanAccess(method, callee, receiver))
		{
			throw new StubException(StubReason.InaccessibleMember, callee.ToString());
		}
	}

	/// <summary>
	/// Checks that the source can create a delegate for a method, which can also be a lambda expression.
	/// </summary>
	/// <param name="function">The method.</param>
	/// <param name="receiver">The static type of the object, or null for a static method.</param>
	public void CheckDelegate(ManagedMethod function, ManagedType? receiver)
	{
		if (!access.IsLambda(method, function))
		{
			CheckCall(function, receiver);
		}
	}

	/// <summary>
	/// The instruction for a direct call.
	/// </summary>
	/// <remarks>
	/// <c>call</c> is for static methods, methods of structures, and for <c>this</c>, <c>base</c> and constructors. Every other call is a
	/// <c>callvirt</c>, which checks the object for null, as C# compilers write it for methods that are not virtual, too.
	/// </remarks>
	/// <param name="callee">The method.</param>
	/// <param name="receiver">The object, or null for a static method.</param>
	public CilOpCode GetCallInstruction(ManagedMethod callee, Term? receiver)
	{
		if (receiver is null || callee.Owner.Kind is not ManagedTypeKind.Reference)
		{
			return CilOpCodes.Call;
		}
		bool isOnThis = VirtualMethods.IsThis(method, receiver);
		if (callee.IsInstanceConstructor)
		{
			return isOnThis && method.IsInstanceConstructor && callee != method && (callee.Owner == method.Owner || callee.Owner == model.GetBaseType(method.Owner))
				? CilOpCodes.Call
				: throw new StubException(StubReason.ConstructorChain, callee.ToString());
		}
		if (callee.Definition.IsVirtual)
		{
			bool isExact = !VirtualMethods.IsOverridable(callee);
			if (!isExact && !(isOnThis && VirtualMethods.IsBaseCall(model, method, callee)))
			{
				throw new StubException(StubReason.DirectCallToOverridableMethod, callee.ToString());
			}
		}
		return isOnThis ? CilOpCodes.Call : CilOpCodes.Callvirt;
	}

	/// <summary>
	/// Whether an effect is the call of another constructor for the object that the method constructs.
	/// </summary>
	public bool IsConstructorChain(Effect effect)
	{
		return IsInConstructor && effect is { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } && VirtualMethods.IsThis(method, effect.Arguments[0]);
	}

	private ManagedType? GetInitializedClass(ManagedType type)
	{
		return Proof.EmissionRules.GetInitializedClass(method, type);
	}
}
