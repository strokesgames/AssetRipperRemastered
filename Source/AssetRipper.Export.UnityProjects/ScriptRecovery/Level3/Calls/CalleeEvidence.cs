namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// How the method that machine code calls was identified.
/// </summary>
/// <remarks>
/// Accessibility alone is not among them: a method that is chosen only because the others cannot be accessed stays unresolved.
/// </remarks>
internal enum CalleeEvidence
{
	/// <summary>The call comes from IL, which names the method.</summary>
	None,
	/// <summary>Only one method has its code at the address.</summary>
	SoleOwner,
	/// <summary>The caller passes the <c>MethodInfo</c> of the method.</summary>
	MethodInfo,
	/// <summary>The types of the arguments fit only one of the methods at the address.</summary>
	ArgumentTypes,
	/// <summary>The call is the constructor chain of a constructor, and only one of the methods is a constructor of the base or the same type.</summary>
	BaseConstructor,
	/// <summary>The slot of the virtual table or the interface names the method.</summary>
	VirtualSlot,
}
