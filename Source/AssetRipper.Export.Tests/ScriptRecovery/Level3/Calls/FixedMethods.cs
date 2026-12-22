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

	/// <summary>
	/// Puts methods at an address.
	/// </summary>
	public void Add(ulong address, params ImmutableArray<ManagedMethod> methods)
	{
		owners.Add(address, methods);
	}

	public ulong? GetAddress(ManagedMethod method)
	{
		foreach ((ulong address, ImmutableArray<ManagedMethod> methods) in owners)
		{
			if (methods.Contains(method))
			{
				return address;
			}
		}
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
