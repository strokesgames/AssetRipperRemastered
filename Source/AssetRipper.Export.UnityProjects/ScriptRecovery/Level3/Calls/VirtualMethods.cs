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
	/// True if <paramref name="method"/> belongs to a base type and no type between hides it.
	/// </returns>
	public static bool IsBaseCall(ManagedModel model, ManagedMethod caller, ManagedMethod method)
	{
		for (ManagedType? type = model.GetBaseType(caller.Owner); type is not null; type = model.GetBaseType(type))
		{
			if (type == method.Owner)
			{
				return true;
			}
			if (Hides(type.Definition!, method.Definition))
			{
				return false;
			}
		}
		return false;
	}

	/// <summary>
	/// The method that a virtual call reaches if the type of the object is known exactly.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="method">The method that is named.</param>
	/// <param name="exact">The type of the object.</param>
	/// <returns>The method, or null if the type does not inherit it.</returns>
	public static ManagedMethod? FindImplementation(ManagedModel model, ManagedMethod method, ManagedType exact)
	{
		for (ManagedType? type = exact; type is not null; type = model.GetBaseType(type))
		{
			if (type == method.Owner)
			{
				return method;
			}
			foreach (MethodDefinition definition in type.Definition?.Methods.Where(m => m is { IsVirtual: true, IsNewSlot: false } && m.Name == method.Definition.Name) ?? [])
			{
				ManagedMethod candidate = model.GetManagedMethod(type, definition, []);
				if (candidate.ReturnType == method.ReturnType && candidate.ArgumentTypes.AsSpan()[1..].SequenceEqual(method.ArgumentTypes.AsSpan()[1..]))
				{
					return candidate;
				}
			}
		}
		return null;
	}

	/// <summary>
	/// The method of <see cref="object"/> that another one overrides, or null.
	/// </summary>
	public static ManagedMethod? FindObjectMethod(ManagedModel model, ManagedMethod method)
	{
		return model.ObjectType.Definition!.Methods
			.Where(m => m.IsVirtual && m.Name == method.Definition.Name)
			.Select(m => model.GetManagedMethod(model.ObjectType, m, []))
			.FirstOrDefault(m => m.ReturnType == method.ReturnType && m.ArgumentTypes.AsSpan()[1..].SequenceEqual(method.ArgumentTypes.AsSpan()[1..]));
	}

	/// <summary>
	/// Whether the name of an inherited method can mean something else in a type and in the types derived from it.
	/// </summary>
	/// <remarks>
	/// If the native compiler puts an override into its caller, what is left is a call of the method that it overrides. <c>base</c>
	/// cannot name that one any more, and a cast makes a virtual call out of it, which ends in the caller again. The same happens if a
	/// type hides the method with <c>new</c>, with an overload that comes first or with another member. So one name is enough.
	/// </remarks>
	/// <param name="type">A type between the one of the method and the one of the caller.</param>
	/// <param name="inherited">The method that the source has to name.</param>
	public static bool Hides(TypeDefinition type, MethodDefinition inherited)
	{
		string? name = GetSourceName(inherited);
		return type.Methods.Any(m => m.Name == inherited.Name)
			|| type.Properties.Any(p => p.Name == name)
			|| type.Events.Any(e => e.Name == name)
			|| type.Fields.Any(f => f.Name == name)
			|| type.NestedTypes.Any(t => t.Name == name);
	}

	/// <summary>
	/// The name by which the source uses a method: that of its property or event if it is an accessor.
	/// </summary>
	private static string? GetSourceName(MethodDefinition method)
	{
		return method.DeclaringType!.Properties.FirstOrDefault(p => p.GetMethod == method || p.SetMethod == method)?.Name
			?? method.DeclaringType.Events.FirstOrDefault(e => e.AddMethod == method || e.RemoveMethod == method)?.Name
			?? method.Name;
	}
}
