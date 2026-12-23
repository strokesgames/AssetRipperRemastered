using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// How well what is in a place on the stack fits a type.
/// </summary>
internal enum PlaceFit
{
	/// <summary>
	/// A part of it has no value, or there is an object where the type has a number.
	/// </summary>
	None,
	/// <summary>
	/// It could be a value of the type.
	/// </summary>
	Possible,
	/// <summary>
	/// Everything that is known about the types of the parts agrees too.
	/// </summary>
	SameType,
}

/// <summary>
/// Compares what is in a place on the stack with a type.
/// </summary>
/// <param name="address">The address of the place.</param>
/// <param name="type">The type.</param>
internal delegate PlaceFit FitPlace(Term address, ManagedType type);
