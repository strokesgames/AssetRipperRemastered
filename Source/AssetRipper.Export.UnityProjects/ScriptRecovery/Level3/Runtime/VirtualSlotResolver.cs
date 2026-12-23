using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Finds the methods that the entries of virtual tables stand for.
/// </summary>
/// <remarks>
/// A slot belongs to the method that introduced it, which is also the one that C# code names in a call. What a class overrides later
/// has the same slot. A derived class can take a slot over with a method of its own only if the two are not related, and then the
/// nearest one counts.
/// </remarks>
internal sealed class VirtualSlotResolver
{
	private readonly ManagedModel model;
	private readonly Func<MethodDefinition, int?> getSlot;

	/// <param name="model">The model of the game.</param>
	/// <param name="getSlot">The slot of a method according to the metadata, or null if it has none.</param>
	public VirtualSlotResolver(ManagedModel model, Func<MethodDefinition, int?> getSlot)
	{
		this.model = model;
		this.getSlot = getSlot;
	}

	/// <inheritdoc cref="IGameMethods.FindVirtualMethod"/>
	public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
	{
		if (type.Kind is not ManagedTypeKind.Reference || type.HasGenericParameters)
		{
			return null;
		}
		// Whatever implements an interface has the table of object at the start.
		ManagedMethod? nearest = null;
		ManagedType? start = type.Definition is { IsInterface: true } ? model.ObjectType : type.Definition is null && type.Parameter is null ? null : type;
		while (start is { Parameter: not null })
		{
			// Only the class in the constraints is known.
			start = model.GetBaseType(start);
		}
		for (ManagedType? current = start; current is not null; current = model.GetBaseType(current))
		{
			if (FindMethod(current, slot) is { } method)
			{
				nearest = method;
				if (method.Definition.IsNewSlot)
				{
					break;
				}
			}
		}
		return nearest;
	}

	/// <inheritdoc cref="IGameMethods.FindInterfaceMethod"/>
	public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
	{
		return interfaceType is { Definition.IsInterface: true, HasGenericParameters: false } ? FindMethod(interfaceType, slot) : null;
	}

	private ManagedMethod? FindMethod(ManagedType type, int slot)
	{
		MethodDefinition? result = null;
		foreach (MethodDefinition method in type.Definition!.Methods)
		{
			// Calling a generic method through the table needs more than the slot.
			if (method.IsVirtual && getSlot(method) == slot)
			{
				if (result is not null || method.GenericParameters.Count > 0)
				{
					return null;
				}
				result = method;
			}
		}
		return result is null ? null : model.GetManagedMethod(type, result, []);
	}
}
