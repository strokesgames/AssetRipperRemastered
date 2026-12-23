using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The native functions of the IL2CPP runtime that generated code calls.
/// </summary>
/// <remarks>
/// <para>
/// Produced by the runtime part, which proves each role from the code of the function and from how generated code uses it. Consumed by
/// the lifter. A function whose role is not proven has none, and a method that calls it stays a stub with
/// <see cref="StubReason.UnknownNativeFunction"/>.
/// </para>
/// <para>
/// An address that belongs to a managed method never has a role. The answers do not depend on the order of the questions.
/// </para>
/// </remarks>
internal interface IRuntimeHelpers
{
	/// <summary>
	/// The helper at an address, or null if it is not a proven one.
	/// </summary>
	RuntimeHelper? Find(ulong address);

	/// <summary>
	/// The functions with a role. There may be several, or none.
	/// </summary>
	IReadOnlyList<RuntimeHelper> GetAll(HelperRole role);

	/// <summary>
	/// The exported function <c>il2cpp_gc_wbarrier_set_field</c>, or null. It takes an object, an address and a reference, stores the
	/// reference at the address and tells the garbage collector.
	/// </summary>
	ulong? StoreFunction { get; }
}
