namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The types that the IL evaluation stack knows.
/// </summary>
internal enum IlStackKind
{
	/// <summary>A number of 32 bits, which every bool, char and shorter integer becomes when it is loaded.</summary>
	Int32,
	/// <summary>A number of 64 bits.</summary>
	Int64,
	/// <summary>A native integer or an unmanaged pointer. It has 64 bits, because only 64-bit games are recovered.</summary>
	NativeInt,
	/// <summary>A <see cref="float"/>. IL2CPP keeps it apart from <see cref="double"/>, although IL has only one type for both.</summary>
	Float32,
	/// <summary>A <see cref="double"/>.</summary>
	Float64,
	/// <summary>A reference to an object, or null.</summary>
	Reference,
	/// <summary>A managed pointer to a location.</summary>
	ByReference,
	/// <summary>A value of a structure type.</summary>
	Struct,
}
