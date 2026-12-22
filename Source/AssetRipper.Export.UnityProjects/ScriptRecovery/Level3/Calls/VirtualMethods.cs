using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Which direct calls of virtual methods C# can express.
/// </summary>
/// <remarks>
/// C# calls a virtual method directly in two cases: with <c>base</c>, or if no other method can take its place. Everywhere else the
/// same source text means a call through the table, which can reach another method.
/// </remarks>
internal static class VirtualMethods
{
	/// <summary>
	/// Whether a derived type can replace a method.
	/// </summary>
	public static bool IsOverridable(ManagedMethod method)
	{
		return method.Definition is { IsVirtual: true, IsFinal: false } && method.Definition.DeclaringType is { IsSealed: false };
	}

	/// <summary>
	/// Whether a term is <c>this</c> of a method.
	/// </summary>
	public static bool IsThis(ManagedMethod method, Term term)
	{
		return method.HasThis && term.Kind is TermKind.Argument && term.Value == UInt128.Zero;
	}

	/// <summary>
	/// Whether <c>base</c> with the name of a virtual method means exactly that method.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="caller">The method that contains the call, on its own <c>this</c>.</param>
	/// <param name="method">The virtual method.</param>
	/// <returns>
	/// True if <paramref name="method"/> belongs to a base type and no type between has a method with the same signature.
	/// </returns>
	public static bool IsBaseCall(ManagedModel model, ManagedMethod caller, ManagedMethod method)
	{
		for (ManagedType? type = model.GetBaseType(caller.Owner); type is not null; type = model.GetBaseType(type))
		{
			if (type == method.Owner)
			{
				return true;
			}
			if (type.Definition!.Methods.Any(m => m.IsVirtual && HasSameSignature(model, type, m, method)))
			{
				return false;
			}
		}
		return false;
	}

	private static bool HasSameSignature(ManagedModel model, ManagedType type, MethodDefinition candidate, ManagedMethod method)
	{
		if (candidate.Name != method.Definition.Name
			|| candidate.Signature!.ParameterTypes.Count != method.Definition.Signature!.ParameterTypes.Count
			|| candidate.GenericParameters.Count != method.GenericArguments.Length)
		{
			return false;
		}
		ManagedMethod other = model.GetManagedMethod(type, candidate, method.GenericArguments);
		return other.ArgumentTypes.Skip(1).SequenceEqual(method.ArgumentTypes.Skip(1));
	}
}
