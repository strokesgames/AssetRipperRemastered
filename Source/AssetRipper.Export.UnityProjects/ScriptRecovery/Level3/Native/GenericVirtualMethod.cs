using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The instance of a generic method that the type of an object decides about.
/// </summary>
/// <remarks>
/// <para>
/// The table of a class only has the generic method and not its instances. So generated code takes that entry and asks the runtime for
/// the instance with the same arguments as in the <c>MethodInfo</c> of the method that the source names. That one also says which entry
/// it is.
/// </para>
/// <para>
/// Nothing has to be known about the function of the runtime. Whatever gets the entry of the object and a method for exactly this entry,
/// and returns what the call then uses as the <c>MethodInfo</c>, has to find the instance.
/// </para>
/// </remarks>
/// <param name="Table">The object, or an <see cref="InterfaceTable"/> for a method of an interface.</param>
/// <param name="Method">The instance that the source names.</param>
internal sealed record GenericVirtualMethod(object Table, ManagedMethod Method)
{
	/// <summary>
	/// The object that the method is called on.
	/// </summary>
	public Term Instance => Table is InterfaceTable table ? table.Instance : (Term)Table;

	/// <summary>
	/// Where the <c>MethodInfo</c> of the instance has the address of its code, or null if that is not known.
	/// </summary>
	public static int? FindPointer(IRuntimeLayout layout)
	{
		return layout.TryGet(RuntimeOffset.MethodVirtualPointer, out int offset) ? offset : null;
	}

	/// <summary>
	/// What a function returns if it finds the instance, or null if it gets anything else.
	/// </summary>
	/// <param name="services">What is known about the game.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="target">The address of the function.</param>
	/// <param name="state">The state at the call.</param>
	public static Term? TryFind(LifterServices services, TermFactory terms, ulong target, NativeState state)
	{
		if (services.Helpers.Find(target) is not null || services.Methods.HasOwner(target)
			|| services.GetHelperArgument(state, 0) is not { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.VirtualMethodInfo, Subject: { } table } entry }
			|| services.GetHelperArgument(state, 1) is not { Kind: TermKind.MethodHandle, Tag: ManagedMethod { GenericArguments.IsEmpty: false } method }
			|| services.Methods.FindSlot(method) is not { } slot || (ulong)slot != entry.Origin
			|| (table is InterfaceTable list && list.Interface != method.Owner))
		{
			return null;
		}
		return terms.Runtime(new RuntimeValue(RuntimeValueKind.GenericVirtualMethodInfo, new GenericVirtualMethod(table, method)), 64);
	}
}
