using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Checks that C# code can use the members that a body names, and in the way that the body uses them.
/// </summary>
internal static class MemberRules
{
	/// <summary>
	/// Whether C# code in the method of an instruction may name the member of the instruction.
	/// </summary>
	/// <param name="rules">What C# allows.</param>
	/// <param name="use">The instruction and the member it names.</param>
	/// <param name="isInitializer">Whether a constructor runs the instruction before it calls the one of its base type.</param>
	public static bool IsAccessible(IAccessRules rules, IlMemberUse use, bool isInitializer)
	{
		ManagedMethod caller = use.Caller;
		ManagedType? receiver = use.Receiver?.Kind is IlStackKind.ByReference ? use.Receiver.Type?.ElementType : use.Receiver?.Type;
		return use.Member switch
		{
			ManagedType type => rules.CanAccess(caller, type),
			ManagedField field => rules.CanAccess(caller, field, field.IsStatic ? null : receiver ?? field.Owner) && (!rules.IsCompilerGenerated(caller, field) || IsAssignment(caller, use, field, isInitializer) || rules.IsLambdaCache(caller, field)) && MayWrite(caller, use, field),
			ManagedMethod method => rules.CanAccess(caller, method, method.IsStatic ? null : receiver ?? method.Owner) && (!rules.IsCompilerGenerated(caller, method) || (use.Code is CilCode.Ldftn && rules.IsLambda(caller, method))),
			_ => false,
		};
	}

	/// <summary>
	/// Describes a <c>call</c> that C# cannot express, or returns null.
	/// </summary>
	/// <remarks>
	/// C# calls no method of an object that may be null. It calls a method that can be overridden through the table of the object,
	/// except for <c>base.M()</c>. That names the implementation that the base type has, so any other one cannot be named.
	/// </remarks>
	/// <param name="model">The types.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="conditions">What is known on the path.</param>
	/// <param name="use">The instruction and the member it names.</param>
	public static string? FindProblemWithDirectCall(ManagedModel model, TermFactory terms, PathConditions conditions, IlMemberUse use)
	{
		ManagedMethod caller = use.Caller;
		if (use is not { Code: CilCode.Call, Member: ManagedMethod { HasThis: true } method, Receiver: { Kind: IlStackKind.Reference } receiver })
		{
			return null;
		}
		bool isOnItself = caller.HasThis && caller.Owner.Kind is ManagedTypeKind.Reference && receiver.Term == terms.Argument(0, caller.ArgumentTypes[0]);
		if (!isOnItself && !use.IsChecked && !conditions.IsNotNull(receiver.Term))
		{
			return $"direct call of {method} on an object that may be null";
		}
		if (!EmissionRules.IsOverridable(method))
		{
			return null;
		}
		if (!isOnItself)
		{
			return $"direct call of {method}, which can be overridden";
		}
		for (ManagedType? type = model.GetBaseType(caller.Owner); type is not null; type = model.GetBaseType(type))
		{
			if (type == method.Owner)
			{
				return null;
			}
			if (VirtualMethods.Hides(type.Definition!, method.Definition))
			{
				return $"{type} overrides or hides {method}";
			}
		}
		return $"direct call of {method}, which is not inherited";
	}

	/// <summary>
	/// Whether an instruction gives a value to a property of the object that a constructor constructs, in a way for which the C# compiler
	/// uses the field.
	/// </summary>
	private static bool IsAssignment(ManagedMethod caller, IlMemberUse use, ManagedField field, bool isInitializer)
	{
		return use.Code is CilCode.Stfld or CilCode.Stsfld
			&& AutoProperties.IsAssignedDirectly(caller, field, isInitializer)
			&& (use.Receiver is null || VirtualMethods.IsThis(caller, use.Receiver.Term));
	}

	/// <summary>
	/// Whether an instruction leaves a <c>readonly</c> field alone or is in a constructor of its type.
	/// </summary>
	private static bool MayWrite(ManagedMethod caller, IlMemberUse use, ManagedField field)
	{
		return use.Code is not (CilCode.Stfld or CilCode.Stsfld)
			|| !field.Definition.IsInitOnly
			|| (caller.Owner == field.Owner && caller.Definition.IsConstructor && caller.IsStatic == field.IsStatic);
	}
}
