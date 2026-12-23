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
	private readonly ExpressionBuilder builder;
	private readonly EmissionRules rules;
	private readonly ObjectExpressions objects;

	public CallExpressions(ExpressionBuilder builder, EmissionRules rules, ObjectExpressions objects)
	{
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
		Term? receiver = callee.IsStatic ? null : call.Arguments[0];
		bool isOnObject = receiver is not null && callee.Owner.Kind is ManagedTypeKind.Reference;
		rules.CheckCall(callee, receiver is null ? null : isOnObject ? builder.GetStaticType(receiver, callee.ArgumentTypes[0]) ?? callee.Owner : callee.Owner);
		CilOpCode opCode = call.Kind is EffectKind.VirtualCall ? CilOpCodes.Callvirt : rules.GetCallInstruction(callee, receiver);
		CilInstruction instruction = CreateInstruction(opCode, call);
		Term? @checked = opCode == CilOpCodes.Callvirt ? receiver : null;
		return new IlExpression(instruction, objects.TryBuildInitialization(effect) ?? BuildArguments(call, 0), @checked, rules.GetInitializedClass(callee), null, call);
	}

	private static CilInstruction CreateInstruction(CilOpCode opCode, Effect call)
	{
		IMethodDescriptor operand = MemberReferences.GetOperand(call.Method!);
		return call.Evidence is CalleeEvidence.InlinedCode or CalleeEvidence.InlinedValue ? new InlinedCall(opCode, operand) : new CilInstruction(opCode, operand);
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
	private IlExpression BuildDelegateTarget(Term target, ManagedMethod function)
	{
		rules.CheckCall(function, function.IsStatic ? null : builder.GetStaticType(target) ?? function.Owner);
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
