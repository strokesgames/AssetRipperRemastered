using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// A value on the IL evaluation stack or in an IL local.
/// </summary>
/// <param name="Term">The value, with 32 bits for <see cref="IlStackKind.Int32"/> and the width of the kind otherwise.</param>
/// <param name="Kind">How IL sees the value.</param>
/// <param name="Type">
/// The static type. It is the class of a reference, or null for the null literal; the pointer type of a managed pointer; the type of
/// a structure; and <see cref="bool"/> for a number that is certainly a bool. For other numbers it is null. A boxed value is a
/// <see cref="IlStackKind.Reference"/> whose type is the type of the value.
/// </param>
/// <param name="Target">
/// For the address of a local or argument that is no variable of the frame, what it points to. <paramref name="Term"/> is then an
/// address that occurs nowhere in the machine code, so nothing can be proven about code that passes it on.
/// </param>
/// <param name="IsBoxed">
/// Whether a value whose type is a generic parameter has gone through <c>box</c>. Without it, IL does not take the value for an object, even
/// if the parameter can only be a reference type.
/// </param>
internal sealed record IlValue(Term Term, IlStackKind Kind, ManagedType? Type, IlSlotPart? Target = null, bool IsBoxed = false)
{
	/// <summary>
	/// Whether the value is an integer.
	/// </summary>
	public bool IsInteger => Kind is IlStackKind.Int32 or IlStackKind.Int64 or IlStackKind.NativeInt;

	/// <summary>
	/// Whether the value is a floating-point number.
	/// </summary>
	public bool IsFloat => Kind is IlStackKind.Float32 or IlStackKind.Float64;

	/// <summary>
	/// Whether the value is certainly 0 or 1, so C# can treat it as a <see cref="bool"/>.
	/// </summary>
	public bool IsBoolean => Kind is IlStackKind.Int32 && (Type is { IsBoolean: true } || TermFacts.GetUnsignedWidth(Term) == 1);
}
