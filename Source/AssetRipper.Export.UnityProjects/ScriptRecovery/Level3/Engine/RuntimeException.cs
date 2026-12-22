namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The exceptions that instructions throw by themselves.
/// </summary>
internal enum RuntimeException
{
	/// <summary>No exception.</summary>
	None,
	/// <summary><see cref="System.NullReferenceException"/></summary>
	NullReference,
	/// <summary><see cref="System.IndexOutOfRangeException"/></summary>
	IndexOutOfRange,
	/// <summary><see cref="System.DivideByZeroException"/></summary>
	DivideByZero,
	/// <summary><see cref="System.OverflowException"/></summary>
	Overflow,
	/// <summary><see cref="System.InvalidCastException"/></summary>
	InvalidCast,
	/// <summary><see cref="System.ArrayTypeMismatchException"/></summary>
	ArrayTypeMismatch,
}
