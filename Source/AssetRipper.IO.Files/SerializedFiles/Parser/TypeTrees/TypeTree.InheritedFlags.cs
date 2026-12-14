namespace AssetRipper.IO.Files.SerializedFiles.Parser.TypeTrees;

public sealed partial class TypeTree
{
	/// <summary>
	/// The type tree blob version Unity 7 writes, from 7000.0.0a13 (generation 26) on.
	/// </summary>
	/// <remarks>
	/// Its byte layout is the same as version 33. The difference is that nodes in a shared subtree no longer store the meta flags
	/// they inherit from their ancestors: the node that references the subtree carries them.
	/// </remarks>
	internal const uint InheritedFlagsOnReferenceBlobVersion = 35;

	/// <summary>
	/// The meta flags a node passes on to all of its descendants when Unity builds a type tree.
	/// </summary>
	/// <remarks>
	/// These are the bits that a version 35 blob leaves out of shared subtree nodes, compared with the flat trees of earlier versions.
	/// <see cref="TransferMetaFlags.AlignBytes"/> and <see cref="TransferMetaFlags.AnyChildUsesAlignBytes"/> are stored on every node,
	/// so leaving these bits out never changes how object data is read.
	/// </remarks>
	public const TransferMetaFlags InheritedMetaFlags =
		TransferMetaFlags.HideInEditor
		| TransferMetaFlags.Unknown5
		| TransferMetaFlags.StrongPPtr
		| TransferMetaFlags.IgnoreInMetaFiles
		| TransferMetaFlags.TransferUsingFlowMappingStyle
		| TransferMetaFlags.DontAnimate
		| TransferMetaFlags.DontValidateUTF8
		| TransferMetaFlags.DisallowSerializedPropertyModification;

	/// <summary>
	/// The flags the descendants of a shared subtree inherit from the node that references it.
	/// </summary>
	/// <param name="referenceNode">The referencing node, with the flags it inherited itself.</param>
	/// <param name="subtree">The referenced subtree.</param>
	private static TransferMetaFlags GetFlagsInheritedBySubtree(TypeTreeNode referenceNode, TypeTree subtree)
	{
		return subtree.BlobVersion >= InheritedFlagsOnReferenceBlobVersion
			? referenceNode.MetaFlag & InheritedMetaFlags
			: TransferMetaFlags.NoTransferFlags;
	}

	/// <summary>
	/// Places a shared subtree node in the referencing tree, so that expanded trees match the flat trees of earlier versions.
	/// </summary>
	private static TypeTreeNode ExpandSubtreeNode(TypeTreeNode node, int levelOffset, int indexOffset, TransferMetaFlags inheritedFlags)
	{
		TypeTreeNode expanded = node.WithOffsets(levelOffset, indexOffset);
		return inheritedFlags == TransferMetaFlags.NoTransferFlags
			? expanded
			: expanded with { MetaFlag = expanded.MetaFlag | inheritedFlags };
	}
}
