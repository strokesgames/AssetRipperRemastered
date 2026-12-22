namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The ways in which a file can differ from what the game shows.
/// </summary>
internal enum CharacterFinding
{
	/// <summary>
	/// A skinned mesh is in the file, but without a skeleton.
	/// </summary>
	RigidMesh,
	/// <summary>
	/// A skinned mesh has vertices whose bone does not exist any more. They are at the origin of the scene, as in the game.
	/// </summary>
	IncompleteSkeleton,
	/// <summary>
	/// A skinned mesh is not in the file.
	/// </summary>
	LeftOutMesh,
	/// <summary>
	/// A skinned mesh is in the file although the game does not show it.
	/// </summary>
	HiddenMesh,
	/// <summary>
	/// A skinned mesh is in the file without some or all of its blend shapes.
	/// </summary>
	LeftOutBlendShapes,
	/// <summary>
	/// A clip of an animated object is not in the file.
	/// </summary>
	LeftOutClip,
	/// <summary>
	/// A clip is in the file without the movement of the whole character.
	/// </summary>
	LeftOutRootMotion,
	/// <summary>
	/// The clips of an animated object are in the file for another object, which would play them in the same way.
	/// </summary>
	SharedClips,
	/// <summary>
	/// The clips of an animated object are in the file, but they do not move a visible mesh.
	/// </summary>
	StillObject,
	/// <summary>
	/// A skinned mesh that the game shows is moved by no clip, although the clips look as if they were made for it.
	/// </summary>
	StillMesh,
}
