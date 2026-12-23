using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;

/// <summary>
/// Addresses that a test gives to methods. Several methods at one address are what the linker makes of methods with the same code.
/// </summary>
internal sealed class FixedMethods : IGameMethods
{
	private readonly SortedDictionary<ulong, ImmutableArray<ManagedMethod>> owners = [];
	private readonly Dictionary<ManagedMethod, ulong> unlisted = [];

	/// <summary>
	/// Puts methods at an address.
	/// </summary>
	public void Add(ulong address, params ImmutableArray<ManagedMethod> methods)
	{
		owners.Add(address, methods);
	}

	/// <summary>
	/// Puts an instance of a generic method at an address without listing it there, because the metadata never names it.
	/// </summary>
	public void AddUnlisted(ulong address, ManagedMethod method)
	{
		unlisted.Add(method, address);
	}

	/// <summary>
	/// The methods that have no body in their source.
	/// </summary>
	public HashSet<ManagedMethod> EngineMethods { get; } = [];

	/// <inheritdoc/>
	public bool HasManagedCode(ManagedMethod method)
	{
		return !EngineMethods.Contains(method);
	}

	public ulong? GetAddress(ManagedMethod method)
	{
		if (unlisted.TryGetValue(method, out ulong shared))
		{
			return shared;
		}
		foreach ((ulong address, ImmutableArray<ManagedMethod> methods) in owners)
		{
			if (methods.Contains(method))
			{
				return address;
			}
		}
		return null;
	}

	public GenericInstances? FindInstances(ManagedMethod method)
	{
		return null;
	}

	public ImmutableArray<ManagedMethod> GetOwners(ulong address)
	{
		return owners.GetValueOrDefault(address, []);
	}

	public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
	{
		return null;
	}

	public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
	{
		return null;
	}
}
