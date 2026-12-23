using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// What C# can say about finalizers, which it only has as destructors.
/// </summary>
/// <remarks>
/// The compiler puts all code of a destructor into a <c>try</c> block, whose <c>finally</c> block calls the finalizer of the base class. No
/// source can call that itself or declare a finalizer in another way. So a body with such a call has to have exactly this form. If the
/// linker has put the finalizer of the base class into the code, the call is missing. That does not matter for the one of
/// <see cref="object"/>, which does nothing. Any other one would run twice, because the compiler adds the call again.
/// </remarks>
internal static class FinalizerRules
{
	/// <summary>
	/// Whether a method is a finalizer.
	/// </summary>
	public static bool IsFinalizer(MethodDefinition method)
	{
		return method.Name == "Finalize" && method.IsVirtual && method.Signature!.ParameterTypes.Count == 0;
	}

	/// <summary>
	/// Describes why the body of a finalizer is that of no destructor, or returns null. Other methods have no problem.
	/// </summary>
	public static string? FindProblem(MethodDefinition method, CilMethodBody body)
	{
		if (!IsFinalizer(method))
		{
			return null;
		}
		if (!body.Instructions.Any(i => i.Operand is IMethodDescriptor { Name.Value: "Finalize" }))
		{
			return HasFinalizerInBase(method.DeclaringType!) ? "finalizer without the call of the base class" : null;
		}
		body.Instructions.CalculateOffsets();
		int count = body.Instructions.Count;
		// The outermost block is the last one in the table. Behind its handler comes only the end of the method.
		return count > 4
			&& body.ExceptionHandlers.LastOrDefault() is { HandlerType: CilExceptionHandlerType.Finally } handler
			&& handler.TryStart?.Offset == 0
			&& handler.HandlerStart?.Offset == body.Instructions[count - 4].Offset
			&& handler.HandlerEnd?.Offset == body.Instructions[count - 1].Offset
			&& body.Instructions[count - 4].OpCode.Code is CilCode.Ldarg_0
			&& body.Instructions[count - 3] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "Finalize" } }
			&& body.Instructions[count - 2].OpCode.Code is CilCode.Endfinally
			&& body.Instructions[count - 1].OpCode.Code is CilCode.Ret
				? null
				: "finalizer that is no destructor";
	}

	/// <summary>
	/// Whether a class between a type and <see cref="object"/> has a finalizer, or one of them is not known.
	/// </summary>
	private static bool HasFinalizerInBase(TypeDefinition type)
	{
		RuntimeContext? context = type.DeclaringModule?.RuntimeContext;
		TypeDefinition current = type;
		while (current.BaseType is { } next)
		{
			if (!next.TryResolve(context, out TypeDefinition? definition))
			{
				return true;
			}
			if (definition.BaseType is not null && definition.Methods.Any(IsFinalizer))
			{
				return true;
			}
			current = definition;
		}
		return false;
	}
}
