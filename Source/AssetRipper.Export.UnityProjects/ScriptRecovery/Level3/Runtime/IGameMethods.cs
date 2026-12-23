using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Connects managed methods with the addresses of their code.
/// </summary>
/// <remarks>
/// Produced by the runtime part from the metadata registration that Cpp2IL reads. Consumed by <see cref="NativeBodyEngine"/>, the
/// callee resolver and the lifter. Safe to share between threads.
/// </remarks>
internal interface IGameMethods
{
	/// <summary>
	/// The addresses at which the code of managed methods starts, sorted.
	/// </summary>
	ImmutableArray<ulong> Addresses => [];

	/// <summary>
	/// The address of the code of a method, or null if it has none, for example because it is abstract.
	/// </summary>
	ulong? GetAddress(ManagedMethod method);

	/// <summary>
	/// The instances of a generic method with code of their own, or null if it has none. An instance without code cannot run, and there is
	/// nothing that a body could contradict.
	/// </summary>
	/// <exception cref="StubException">The type of a generic argument cannot be expressed.</exception>
	GenericInstances? FindInstances(ManagedMethod method);

	/// <summary>
	/// Whether the source of a method has a body. An <c>extern</c> method and the methods of a delegate have none.
	/// </summary>
	/// <remarks>
	/// IL2CPP still compiles code for them, which looks for the function of the engine by the name of the method and calls it. Read as
	/// any other code, such a method would call itself for ever.
	/// </remarks>
	bool HasManagedCode(ManagedMethod method)
	{
		return true;
	}

	/// <summary>
	/// All methods whose code is at an address, in metadata order. Empty if the address is not that of a managed method.
	/// </summary>
	/// <remarks>
	/// The linker folds functions with the same bytes, so there can be hundreds. The list must be complete, instances of generic
	/// methods included: <see cref="ICalleeResolver"/> takes the only owner as proven.
	/// </remarks>
	ImmutableArray<ManagedMethod> GetOwners(ulong address);

	/// <summary>
	/// Whether an address is that of a managed method.
	/// </summary>
	bool HasOwner(ulong address)
	{
		return !GetOwners(address).IsEmpty;
	}

	/// <summary>
	/// The method that a slot of the table of a class stands for, declared by the class or one of its bases, or null.
	/// </summary>
	/// <param name="type">The static type of the receiver.</param>
	/// <param name="slot">The number of the entry in the table.</param>
	ManagedMethod? FindVirtualMethod(ManagedType type, int slot);

	/// <summary>
	/// The number of the entry that a method has in the table of its class, or in the part of the table that belongs to its interface.
	/// Null if it has none.
	/// </summary>
	int? FindSlot(ManagedMethod method)
	{
		return null;
	}

	/// <summary>
	/// The method of an interface by its position in the interface, or null.
	/// </summary>
	ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot);
}
