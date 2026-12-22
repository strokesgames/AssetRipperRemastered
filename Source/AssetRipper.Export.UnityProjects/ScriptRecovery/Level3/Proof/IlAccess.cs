using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The kind of location that an instruction such as <c>ldind.u1</c> or <c>stelem</c> is made for.
/// </summary>
/// <param name="Type">The type that the instruction names, or null.</param>
/// <param name="Kind">What the value is on the stack, or null if the instruction does not say it.</param>
/// <param name="Width">The number of bits in memory, or 0 if the instruction does not say it.</param>
/// <param name="IsSigned">Whether a narrow number is widened with its sign, or null if that does not matter.</param>
internal sealed record IlAccess(ManagedType? Type, IlStackKind? Kind = null, int Width = 0, bool? IsSigned = null)
{
	/// <summary>
	/// Whether the instruction treats a location of a type as what it is.
	/// </summary>
	/// <remarks>
	/// Everything else would read or write the location as another type, which only unsafe code does.
	/// </remarks>
	public bool Fits(ManagedType location)
	{
		return (Type is null || Type == location)
			&& (Kind is null || Kind == IlConversions.GetStackKind(location))
			&& (Width == 0 || Width == location.Width)
			&& (IsSigned is null || IsSigned == location.IsSigned);
	}
}
