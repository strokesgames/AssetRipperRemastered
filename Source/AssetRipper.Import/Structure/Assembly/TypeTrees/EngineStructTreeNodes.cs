using AssetRipper.SerializationLogic;

namespace AssetRipper.Import.Structure.Assembly.TypeTrees;

/// <summary>
/// Recognizes type tree nodes of engine structs that are read with a hand-written type, the same type a script field of that struct gets.
/// </summary>
internal static class EngineStructTreeNodes
{
	private const string BitsFieldName = "m_Bits";

	/// <summary>
	/// Get the namespace for the type of a structure node.
	/// </summary>
	/// <param name="typeName">The type name the structure type is created with.</param>
	/// <param name="node">The structure node.</param>
	/// <returns>
	/// <see cref="MonoUtils.UnityEngineNamespace"/> for a <c>UnityEngine.RenderingLayerMask</c>, so it is read as
	/// <see cref="Serializable.RenderingLayerMask"/>; otherwise <see langword="null"/>, like every other type tree type.
	/// </returns>
	/// <remarks>
	/// Type trees do not record namespaces, so without this the struct is read as a generic structure, and the YAML walker drops the
	/// version 0 that Unity writes for it.
	/// </remarks>
	public static string? GetNamespace(string typeName, TypeTreeNodeStruct node)
	{
		return IsRenderingLayerMask(typeName, node) ? MonoUtils.UnityEngineNamespace : null;
	}

	/// <summary>
	/// Determine whether a structure node holds a <c>UnityEngine.RenderingLayerMask</c>.
	/// </summary>
	/// <param name="typeName">The type name the structure type is created with.</param>
	/// <param name="node">The structure node.</param>
	/// <returns><see langword="true"/> if the node is named after the struct's native class and has its layout.</returns>
	/// <remarks>
	/// The managed struct declares the native class <c>RenderingLayerMask</c>, which names its node, and its only serialized field is
	/// the unsigned 32 bit <c>m_Bits</c>. Requiring that layout keeps other types of the same name, such as game structs, generic.
	/// </remarks>
	public static bool IsRenderingLayerMask(string typeName, TypeTreeNodeStruct node)
	{
		return typeName == MonoUtils.RenderingLayerMaskName
			&& node.TypeName == MonoUtils.RenderingLayerMaskName
			&& node.Count == 1
			&& node[0].Name == BitsFieldName
			&& node[0].Count == 0
			&& node[0].TypeName is "unsigned int" or "UInt32" or "uint";
	}
}
