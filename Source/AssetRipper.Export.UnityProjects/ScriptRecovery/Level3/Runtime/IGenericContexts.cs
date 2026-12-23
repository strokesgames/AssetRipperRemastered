using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The tables through which shared generic code reaches the types and methods that depend on its generic arguments.
/// </summary>
/// <remarks>
/// <para>
/// Code that is shared by several instances cannot name such a type or method by a global variable. The runtime makes a table for every
/// instance of a generic type and of a generic method instead, and the code gets there through the <c>MethodInfo</c> that its caller
/// passes. The binary has one list for each definition, which says what is in the tables in terms of the generic parameters.
/// </para>
/// <para>
/// Safe to share between threads.
/// </para>
/// </remarks>
internal interface IGenericContexts
{
	/// <summary>
	/// An entry of the table of a type, with the generic arguments of the type applied.
	/// </summary>
	/// <param name="owner">The instance of a generic type.</param>
	/// <param name="index">The position in the table.</param>
	/// <returns>
	/// The entry. It is null for the method that a value type has for a constrained call, which the runtime looks up itself.
	/// </returns>
	/// <exception cref="StubException">There is no such entry, or it does not resolve.</exception>
	MetadataSlot? Find(ManagedType owner, int index);

	/// <summary>
	/// An entry of the table of a method, with the generic arguments of the method and of its type applied.
	/// </summary>
	/// <param name="owner">The instance of a generic method.</param>
	/// <param name="index">The position in the table.</param>
	/// <returns>The entry, or null for the same case.</returns>
	/// <exception cref="StubException">There is no such entry, or it does not resolve.</exception>
	MetadataSlot? Find(ManagedMethod owner, int index);
}
