namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// The kinds of sections in the answers for the scene viewer. The numbers are part of the format.
/// </summary>
public enum ViewerSection
{
	/// <summary>
	/// The description of the scene as UTF-8 JSON.
	/// </summary>
	Header = 1,
	/// <summary>
	/// The number of the parent for each object, -1 for one at the top.
	/// </summary>
	Parents,
	/// <summary>
	/// One byte with <see cref="ViewerObjectFlags"/> for each object.
	/// </summary>
	Flags,
	/// <summary>
	/// Where the name of each object starts in <see cref="Names"/>, and the end of the last one.
	/// </summary>
	NameOffsets,
	/// <summary>
	/// The names of all objects as UTF-8, without separators.
	/// </summary>
	Names,
	/// <summary>
	/// The first three rows of the world matrix of each object, for column vectors.
	/// </summary>
	Worlds,
	/// <summary>
	/// For each instance the number of its object and the number of the object whose matrix it uses, or -1.
	/// </summary>
	Instances,
	/// <summary>
	/// For each instance the scale and offset of its place in the light map.
	/// </summary>
	InstanceLightmaps,
	/// <summary>
	/// The color of each instance as RGBA bytes.
	/// </summary>
	InstanceColors,
	/// <summary>
	/// Where the classes of each object start in <see cref="Classes"/>, and the end of the last one.
	/// </summary>
	ClassOffsets,
	/// <summary>
	/// Numbers of class names in the header.
	/// </summary>
	Classes,
	/// <summary>
	/// One byte with <see cref="ViewerInstanceFlags"/> for each instance.
	/// </summary>
	InstanceFlags,
	/// <summary>
	/// One mesh.
	/// </summary>
	Mesh = 20,
	/// <summary>
	/// The number of a mesh that could not be read, and the reason.
	/// </summary>
	MeshProblem,
	/// <summary>
	/// One texture.
	/// </summary>
	Texture = 30,
	/// <summary>
	/// The number of a texture that could not be read, and the reason.
	/// </summary>
	TextureProblem,
}
