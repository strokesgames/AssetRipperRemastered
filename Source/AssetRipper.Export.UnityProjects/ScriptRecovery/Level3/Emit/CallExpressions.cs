using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Calls methods and creates objects.
/// </summary>
internal sealed class CallExpressions
{
	private readonly ManagedModel model;
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;
	private readonly ObjectExpressions objects;

	public CallExpressions(ManagedModel model, ExpressionBuilder builder, EmissionRules rules, ObjectExpressions objects)
	{
		this.model = model;
		this.objects = objects;
		this.builder = builder;
		this.rules = rules;
	}

	/// <summary>
	/// Makes a call, or creates an object if the call is that of its constructor.
	/// </summary>
	/// <param name="effect">The number of the call.</param>
	public IlExpression Build(int effect)
	{
		Effect call = builder.Timeline.Effects[effect];
		ManagedMethod callee = call.Method!;
		CheckReturnType(callee.ReturnType);
		if (FindAllocation(effect) is { } allocation)
		{
			rules.CheckCall(callee, allocation.Type);
			CilInstruction creation = CreateInstruction(CilOpCodes.Newobj, call);
			ImmutableArray<IlExpression> arguments = call.Arguments is [_, Term target, { Kind: TermKind.MethodHandle, Tag: ManagedMethod function }] && callee.Owner.Definition!.IsDelegate
				? [BuildDelegateTarget(target, function), new IlExpression([], new CilInstruction(CilOpCodes.Ldftn, MemberReferences.GetOperand(function)))]
				: BuildArguments(call, 1);
			return new IlExpression(creation, arguments, null, null, null, allocation, call);
		}
		if (IsConstructedInVariable(effect))
		{
			// C# has no other way to call the constructor of a structure.
			rules.CheckCall(callee, callee.Owner);
			IlExpression created = new(new CilInstruction(CilOpCodes.Newobj, MemberReferences.GetOperand(callee)), BuildArguments(call, 1), null, (ManagedType?)null, null, call);
			return created.Then(builder.GetVariable(call.Arguments[0]).Store());
		}
		if (call.Kind is EffectKind.Call && FindNamed(call) is { } named)
		{
			// The source calls the method on the value, and the instruction finds the one that its type inherits.
			ImmutableArray<IlExpression> operands = BuildArguments(call, 1).Insert(0, builder.BuildReference(call.Arguments[0], model.ObjectType));
			return new IlExpression(new CilInstruction(CilOpCodes.Callvirt, MemberReferences.GetOperand(named)), operands, call.Arguments[0], (ManagedType?)null, null, call);
		}
		if (FindParameter(call) is { } parameter && IsInPlace(effect))
		{
			// The source calls the method on the field or element. A copy would be the same for a reference, but if somebody uses the method with a
			// structure, the call can change it.
			rules.CheckCall(callee, parameter);
			Term place = call.Arguments[0].Arguments[1];
			IlExpression address = builder.BuildAddress(place, parameter, false);
			if (place.Kind is TermKind.ElementAddress)
			{
				// Otherwise the array would have to have elements of exactly this type.
				address = address.WithPrefix(new CilInstruction(CilOpCodes.Readonly));
			}
			ImmutableArray<IlExpression> operands = BuildArguments(call, 1).Insert(0, address);
			return new IlExpression(CreateInstruction(CilOpCodes.Callvirt, call), operands, call.Arguments[0], null, call.Arguments[0], call)
				.WithPrefix(new CilInstruction(CilOpCodes.Constrained, parameter.Signature.ToTypeDefOrRef()));
		}
		if (FindConstraint(call) is { } constraint)
		{
			// The source calls the method on the value itself. For a value type, a box would be a copy that nobody else sees.
			rules.CheckCall(callee, constraint);
			ImmutableArray<IlExpression> operands = BuildArguments(call, 1).Insert(0, builder.Structures.BuildAddressOfValue(call.Arguments[0]));
			return new IlExpression(CreateInstruction(CilOpCodes.Callvirt, call), operands, call.Arguments[0], (ManagedType?)null, null, call)
				.WithPrefix(new CilInstruction(CilOpCodes.Constrained, constraint.Signature.ToTypeDefOrRef()));
		}
		Term? receiver = callee.IsStatic ? null : call.Arguments[0];
		bool isOnObject = receiver is not null && callee.Owner.Kind is ManagedTypeKind.Reference;
		rules.CheckCall(callee, receiver is null ? null : isOnObject ? builder.GetStaticType(receiver, callee.ArgumentTypes[0]) ?? callee.Owner : callee.Owner);
		CilOpCode opCode = call.Kind is EffectKind.VirtualCall ? CilOpCodes.Callvirt : rules.GetCallInstruction(callee, receiver);
		CilInstruction instruction = CreateInstruction(opCode, call);
		Term? @checked = opCode == CilOpCodes.Callvirt ? receiver : null;
		return new IlExpression(instruction, objects.TryBuildInitialization(effect) ?? BuildArguments(call, 0), @checked, rules.GetInitializedClass(callee), null, call);
	}

	/// <summary>
	/// Whether a call needs the address of a value that is not in an argument or local yet.
	/// </summary>
	/// <param name="effect">The number of the call.</param>
	public bool NeedsLocal(int effect)
	{
		Effect call = builder.Timeline.Effects[effect];
		return FindParameter(call) is not null && !builder.Structures.HasAddress(call.Arguments[0]) && !IsInPlace(effect);
	}

	/// <summary>
	/// Whether the object of a call is still in the field or element that it was read from when the call is made. A property gives a copy, and so
	/// does a field that is read-only.
	/// </summary>
	private bool IsInPlace(int effect)
	{
		return builder.Timeline.Effects[effect].Arguments[0] is { Kind: TermKind.Load, Arguments: [_, { Kind: TermKind.FieldAddress or TermKind.ElementAddress } place] } value
			&& builder.Locals.Find(value) is null
			&& !(place.Tag is ManagedField field && (field.Definition.IsInitOnly || rules.FindAccessor(field, false) is not null))
			&& builder.Timeline.IsAlive(value, effect);
	}

	/// <summary>
	/// The generic parameter in the prefix <c>constrained.</c> of a call, or null if the call needs none or its object has no address.
	/// </summary>
	private ManagedType? FindConstraint(Effect call)
	{
		return FindParameter(call) is { } parameter && builder.Structures.HasAddress(call.Arguments[0]) ? parameter : null;
	}

	/// <summary>
	/// The generic parameter that is the type of the object of a call, if value types can replace it, too.
	/// </summary>
	private ManagedType? FindParameter(Effect call)
	{
		return call is { Kind: EffectKind.Call or EffectKind.VirtualCall, Method: { IsStatic: false, IsInstanceConstructor: false, Owner.Kind: ManagedTypeKind.Reference } callee, Arguments: [Term receiver, ..] }
			&& builder.GetStaticType(receiver) is { Kind: ManagedTypeKind.Reference, Parameter: { } parameter } type
			&& GenericConstraints.GetRestriction(model, parameter) is ParameterRestriction.None
			&& model.IsAssignable(type, callee.Owner)
				? type
				: null;
	}

	/// <summary>
	/// The method of <see cref="object"/> that the source names if a call is on a value in a box and reaches a method that the type of the
	/// value inherits, such as <c>ToString</c> of an enum. Null for every other call.
	/// </summary>
	private ManagedMethod? FindNamed(Effect call)
	{
		return call.Method is { IsStatic: false, Owner.Kind: ManagedTypeKind.Reference, Definition.IsVirtual: true } callee
			&& call.Arguments[0].Kind is TermKind.Result
			&& builder.Timeline.Effects[builder.Timeline.GetEffect(call.Arguments[0])] is { Kind: EffectKind.Box }
				? VirtualMethods.FindObjectMethod(model, callee)
				: null;
	}

	private static CilInstruction CreateInstruction(CilOpCode opCode, Effect call)
	{
		IMethodDescriptor operand = MemberReferences.GetOperand(call.Method!);
		return call.Evidence is CalleeEvidence.InlinedCode or CalleeEvidence.InlinedValue ? new InlinedCall(opCode, operand, call.Frames) : new CilInstruction(opCode, operand);
	}

	/// <summary>
	/// Whether a call is that of a constructor that fills a variable, and the variable can get the finished structure instead.
	/// </summary>
	/// <remarks>
	/// Only a <c>call</c> of the constructor runs the static constructor before, so the machine code shows which of the two it was. The
	/// constructor must not see the old value of the variable.
	/// </remarks>
	private bool IsConstructedInVariable(int effect)
	{
		Effect call = builder.Timeline.Effects[effect];
		return call is { Kind: EffectKind.Call, Method: { IsInstanceConstructor: true, Owner: { Kind: ManagedTypeKind.Struct } type } constructor }
			&& call.Arguments[0] is { Kind: TermKind.VariableAddress } variable
			&& variable.Tag == type
			&& !(effect > 0 && builder.Timeline.Effects[effect - 1] is { Kind: EffectKind.ClassInitialization } initialization && initialization.Type == type)
			&& !VariableUse.Find(constructor, call.Arguments, 1).CanChange((int)variable.Value);
	}

	/// <summary>
	/// The number of the call that constructs a new object.
	/// </summary>
	/// <param name="allocation">The number of the allocation.</param>
	/// <exception cref="StubException">The next effect is not the constructor of the object.</exception>
	public int FindConstructorCall(int allocation)
	{
		int call = allocation + 1;
		return call < builder.Timeline.End && FindAllocation(call) is not null
			? call
			: throw new StubException(StubReason.NotExpressible, $"{builder.Timeline.Effects[allocation].Type} without a constructor");
	}

	/// <summary>
	/// The allocation right before an effect that constructs the object, or null.
	/// </summary>
	public Effect? FindAllocation(int effect)
	{
		return effect > 0
			&& builder.Timeline.Effects[effect] is { Kind: EffectKind.Call, Method: { IsInstanceConstructor: true } constructor } call
			&& builder.Timeline.Effects[effect - 1] is { Kind: EffectKind.Allocate } allocation
			&& call.Arguments[0] == allocation.Result
			&& constructor.Owner == allocation.Type
			? allocation
			: null;
	}

	/// <summary>
	/// The object that a delegate calls its method on, or null for a static method.
	/// </summary>
	/// <summary>
	/// Writes a lambda expression without variables as C# compilers do, so that the decompiler recognizes it.
	/// </summary>
	public IlExpression BuildLambda(Effect effect)
	{
		ManagedField cache = (ManagedField)effect.Arguments[0].Tag!;
		ManagedField instance = (ManagedField)effect.Arguments[1].Tag!;
		ManagedMethod lambda = (ManagedMethod)effect.Arguments[2].Tag!;
		ManagedMethod constructor = model.GetManagedMethod(effect.Type!, effect.Type!.Definition!.Methods.Single(m => m.IsConstructor && !m.IsStatic), []);
		rules.CheckDelegate(lambda, instance.Type);
		IlExpression load = new(new CilInstruction(CilOpCodes.Ldsfld, MemberReferences.GetOperand(cache)), [], null, rules.GetInitializedClass(cache), (Term?)null, effect);
		return load.OrElse(
			new CilInstruction(CilOpCodes.Ldsfld, MemberReferences.GetOperand(instance)),
			new CilInstruction(CilOpCodes.Ldftn, MemberReferences.GetOperand(lambda)),
			new CilInstruction(CilOpCodes.Newobj, MemberReferences.GetOperand(constructor)),
			new CilInstruction(CilOpCodes.Dup),
			new CilInstruction(CilOpCodes.Stsfld, MemberReferences.GetOperand(cache)));
	}

	private IlExpression BuildDelegateTarget(Term target, ManagedMethod function)
	{
		rules.CheckDelegate(function, function.IsStatic ? null : builder.GetStaticType(target) ?? function.Owner);
		if (VirtualMethods.IsOverridable(function))
		{
			// The source would name the method that the object has instead.
			throw new StubException(StubReason.DirectCallToOverridableMethod, function.ToString());
		}
		if (function.IsStatic != target.IsZero || function.Owner.Kind is not ManagedTypeKind.Reference)
		{
			throw new StubException(StubReason.NotExpressible, $"delegate for {function}");
		}
		return builder.BuildReference(target, function.IsStatic ? null : function.Owner);
	}

	private ImmutableArray<IlExpression> BuildArguments(Effect call, int start)
	{
		ImmutableArray<IlExpression>.Builder arguments = ImmutableArray.CreateBuilder<IlExpression>();
		for (int i = start; i < call.Arguments.Length; i++)
		{
			ManagedType type = call.Method!.ArgumentTypes[i];
			arguments.Add(type.Kind is ManagedTypeKind.ByReference && StructureExpressions.IsValue(call.Arguments[i])
				? builder.Structures.BuildAddressOfValue(call.Arguments[i])
				: type.Kind is ManagedTypeKind.ByReference
				? builder.BuildAddress(call.Arguments[i], type.ElementType!, !ReadOnlyLocations.IsReadOnly(call.Method, i))
				: builder.Build(call.Arguments[i], type));
		}
		return arguments.ToImmutable();
	}

	/// <summary>
	/// Checks that the source could at least write the call as a statement.
	/// </summary>
	private static void CheckReturnType(ManagedType type)
	{
		StubReason? reason = type.Kind switch
		{
			ManagedTypeKind.Pointer => StubReason.UnsafeCode,
			ManagedTypeKind.GenericParameter => StubReason.GenericCode,
			_ => null,
		};
		if (reason is { } found)
		{
			throw new StubException(found, type.ToString());
		}
	}
}
