namespace AssetRipper.Export.Modules.Models.Characters.Skins;

/// <summary>
/// Why a skinned renderer gets no skeleton in the file.
/// </summary>
internal enum SkinProblem
{
	None,
	/// <summary>
	/// The mesh has no weights. Usually it is only there for its blend shapes.
	/// </summary>
	NoWeights,
	/// <summary>
	/// The mesh has weights, but the renderer does not say which objects are the bones. Unity's option "Optimize Game Objects" does that.
	/// </summary>
	NoBones,
	/// <summary>
	/// No object is left of any bone that moves the mesh.
	/// </summary>
	MissingBones,
	/// <summary>
	/// A vertex belongs to a bone that is not in the list.
	/// </summary>
	UnknownBone,
	/// <summary>
	/// A weight is not a number, or the bind matrix of a bone cannot be inverted.
	/// </summary>
	DamagedData,
	/// <summary>
	/// The bones do not have a common parent. glTF demands one.
	/// </summary>
	SeveralRoots,
}
