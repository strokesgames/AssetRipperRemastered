using AsmResolver.DotNet;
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
	/// Whether C# code in a method may name the member of an instruction.
	/// </summary>
	public static bool IsAccessible(IAccessRules rules, ManagedMethod caller, IlMemberUse use)
	{
		ManagedType? receiver = use.Receiver?.Kind is IlStackKind.ByReference ? use.Receiver.Type?.ElementType : use.Receiver?.Type;
		return use.Member switch
		{
			ManagedType type => rules.CanAccess(caller, type),
			ManagedField field => rules.CanAccess(caller, field, field.IsStatic ? null : receiver ?? field.Owner) && !rules.IsCompilerGenerated(caller, field) && MayWrite(caller, use, field),
			ManagedMethod method => rules.CanAccess(caller, method, method.IsStatic ? null : receiver ?? method.Owner) && !rules.IsCompilerGenerated(caller, method),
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
	/// <param name="caller">The method that contains the instruction.</param>
	/// <param name="use">The instruction and the member it names.</param>
	public static string? FindProblemWithDirectCall(ManagedModel model, TermFactory terms, PathConditions conditions, ManagedMethod caller, IlMemberUse use)
	{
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
			if (type.Definition!.Methods.Any(m => MayOverride(m, method.Definition)))
			{
				return $"{type} overrides {method}";
			}
		}
		return $"direct call of {method}, which is not inherited";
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

	/// <summary>
	/// Whether a method may take the place of an inherited one. Only the number of parameters is compared, so it can say so too often.
	/// </summary>
	private static bool MayOverride(MethodDefinition method, MethodDefinition inherited)
	{
		return method.IsVirtual
			&& method.Name == inherited.Name
			&& method.Signature?.ParameterTypes.Count == inherited.Signature?.ParameterTypes.Count;
	}
}
