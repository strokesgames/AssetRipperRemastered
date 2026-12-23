using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// How a caller reads the result of a call for the first time.
/// </summary>
/// <remarks>
/// Compilers read a <see cref="byte"/> and an <see cref="int"/> in different ways, because the upper bits of the register are open.
/// </remarks>
/// <param name="Width">The number of bits that are read, or zero if that is not known.</param>
/// <param name="IsFloat">Whether they are read from the register for floating-point numbers.</param>
/// <param name="IsSigned">Whether they are widened with or without a sign. Null if that is not known.</param>
internal sealed record ResultUse(int Width, bool IsFloat, bool? IsSigned)
{
	/// <summary>
	/// Whether a method that returns a type is read in this way.
	/// </summary>
	public bool Fits(ManagedType returnType)
	{
		return returnType.Kind switch
		{
			ManagedTypeKind.Float => IsFloat && (Width == 0 || returnType.Width == Width),
			ManagedTypeKind.Integer => !IsFloat && returnType.Width == Width && (IsSigned is null || returnType.IsSigned == IsSigned),
			ManagedTypeKind.Reference or ManagedTypeKind.ByReference or ManagedTypeKind.Pointer => !IsFloat && Width == 64,
			ManagedTypeKind.Struct => true,
			_ => false,
		};
	}
}
