using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Endian;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.SourceGenerated;

namespace AssetRipper.Import.AssetCreation;

/// <summary>
/// Reads Unity 6 PlayerSettings with the release fields that the embedded type trees are missing.
/// </summary>
/// <remarks>
/// PlayerSettings (class 129) has no generated class and is read with the embedded type trees. Unity 6 players differ
/// from those trees in two known ways:
/// <list type="bullet">
/// <item>Every examined Unity 6 player stores four bytes more than the release tree, between
/// <c>legacyClampBlendShapeWeights</c> and <c>allowedHttpConnections</c>. They are read as the release-only flag
/// <c>captureStartupLogsBaked</c> (a bool padded to four bytes) between <c>insecureHttpOption</c> and
/// <c>androidVulkanDenyFilterList</c>: 6000.0 to 6000.2 players list that field name next to those two fields, and
/// 6000.3 and later players, which no longer contain the name, have the same four extra bytes in the same range. Without them, every later field is read four bytes early: on Unity
/// 6000.3 and later the real <c>allowedHttpConnections</c> is left over at the end of the object.</item>
/// <item>Unity 6000.3 releases newer than 6000.3.20f1, the newest 6000.3 layout in the trees, store the iOS thermal state
/// settings after <c>preserveFramebufferAlpha</c>, which the trees only have from 6000.5 on. Releases of other minor
/// versions that are newer than the trees try these settings too.</item>
/// </list>
/// A corrected layout is used only when it reads the object to its last byte. Otherwise the default handling applies.
/// </remarks>
internal static class PlayerSettingsLayout
{
	private const int PlayerSettingsClassID = 129;
	private const ushort Unity6Major = 6000;

	private const string CaptureStartupLogsBakedName = "captureStartupLogsBaked";
	private const string InsecureHttpOptionName = "insecureHttpOption";
	private const string AndroidVulkanDenyFilterListName = "androidVulkanDenyFilterList";
	private const string PreserveFramebufferAlphaName = "preserveFramebufferAlpha";
	private const string AdjustIOSFPSUsingThermalStateName = "adjustIOSFPSUsingThermalState";

	/// <summary>
	/// Reads <paramref name="assetData"/> as PlayerSettings with a corrected Unity 6 layout.
	/// </summary>
	/// <param name="assetInfo">The asset to create.</param>
	/// <param name="assetData">The serialized release data of the asset.</param>
	/// <param name="version">The Unity version whose layout is used.</param>
	/// <param name="asset">The asset, if a corrected layout read all of its data.</param>
	/// <returns>True if a corrected layout read the asset exactly.</returns>
	public static bool TryRead(AssetInfo assetInfo, ReadOnlySpan<byte> assetData, UnityVersion version, [NotNullWhen(true)] out IUnityObjectBase? asset)
	{
		asset = null;
		if (assetInfo.ClassID != PlayerSettingsClassID || version.Major != Unity6Major || !assetInfo.Collection.Flags.IsRelease())
		{
			return false;
		}
		if (!TypeTreeNodeStruct.TryMakeFromTpk((ClassIDType)PlayerSettingsClassID, version, out TypeTreeNodeStruct releaseRoot, out TypeTreeNodeStruct editorRoot))
		{
			return false;
		}

		foreach (Layout layout in GetCandidateLayouts(releaseRoot, editorRoot, version))
		{
			TypeTreeObject candidate = TypeTreeObject.Create(assetInfo, layout.Release, layout.Editor, ITypeResolver.Null);
			if (ReadsExactly(candidate, assetData))
			{
				Logger.Info(LogCategory.Import, $"PlayerSettings for Unity {version} was read with {layout.Description}, which the embedded type trees lack.");
				asset = candidate;
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// The corrected layouts to try for <paramref name="version"/>, most specific first.
	/// </summary>
	private static IEnumerable<Layout> GetCandidateLayouts(TypeTreeNodeStruct releaseRoot, TypeTreeNodeStruct editorRoot, UnityVersion version)
	{
		if (!TryInsertCaptureStartupLogsBaked(releaseRoot, out TypeTreeNodeStruct releaseWithFlag))
		{
			yield break;
		}

		if (IsNewerThanKnownReleases(version)
			&& TryInsertThermalStateSettings(releaseWithFlag, out TypeTreeNodeStruct releaseWithThermalState)
			&& TryInsertThermalStateSettings(editorRoot, out TypeTreeNodeStruct editorWithThermalState))
		{
			yield return new Layout(releaseWithThermalState, editorWithThermalState, $"the release field {CaptureStartupLogsBakedName} and the iOS thermal state settings");
		}

		yield return new Layout(releaseWithFlag, editorRoot, $"the release field {CaptureStartupLogsBakedName}");
	}

	/// <summary>
	/// Whether <paramref name="version"/> is newer than every release of its minor version in the embedded type trees.
	/// </summary>
	/// <remarks>
	/// Unity added the iOS thermal state settings to 6000.3 after 6000.3.20f1, the newest 6000.3 release in the trees:
	/// they were verified in 6000.3.24f1, 6000.3.26f1 and 6000.3.28f1 players and are absent in 6000.3.18f1 players.
	/// Other minor versions whose trees lack the settings, such as 6000.4, may have received them in a later release in
	/// the same way. So the settings are tried for every release that is newer than the trees of its minor version, and
	/// each candidate layout is checked against the data. For releases that the trees cover, the trees are trusted.
	/// </remarks>
	private static bool IsNewerThanKnownReleases(UnityVersion version)
	{
		foreach (UnityVersion known in SourceTpk.Versions)
		{
			if (known.Major == version.Major && known.Minor == version.Minor && known >= version)
			{
				return false;
			}
		}
		return true;
	}

	private static bool TryInsertCaptureStartupLogsBaked(TypeTreeNodeStruct releaseRoot, out TypeTreeNodeStruct result)
	{
		int nextIndex = IndexOf(releaseRoot, AndroidVulkanDenyFilterListName);
		if (nextIndex < 1
			|| IndexOf(releaseRoot, CaptureStartupLogsBakedName) >= 0
			|| releaseRoot[nextIndex - 1].Name != InsecureHttpOptionName)
		{
			result = default;
			return false;
		}

		// The platform value of the editor-only map captureStartupLogs, followed by an alignment to four bytes.
		TypeTreeNodeStruct flag = new("bool", CaptureStartupLogsBakedName, 1, TransferMetaFlags.AlignBytes, []);
		result = Insert(releaseRoot, nextIndex, [flag]);
		return true;
	}

	private static bool TryInsertThermalStateSettings(TypeTreeNodeStruct root, out TypeTreeNodeStruct result)
	{
		int previousIndex = IndexOf(root, PreserveFramebufferAlphaName);
		if (previousIndex < 0 || IndexOf(root, AdjustIOSFPSUsingThermalStateName) >= 0)
		{
			result = default;
			return false;
		}

		// The same fields and alignment as in the Unity 6000.5 type trees.
		TypeTreeNodeStruct[] fields =
		[
			new("bool", AdjustIOSFPSUsingThermalStateName, 1, TransferMetaFlags.AlignBytes, []),
			new("int", "thermalStateSeriousIOSFPS", 1, TransferMetaFlags.NoTransferFlags, []),
			new("int", "thermalStateCriticalIOSFPS", 1, TransferMetaFlags.AlignBytes, []),
		];
		result = Insert(root, previousIndex + 1, fields);
		return true;
	}

	private static int IndexOf(TypeTreeNodeStruct root, string name)
	{
		for (int i = 0; i < root.Count; i++)
		{
			if (root[i].Name == name)
			{
				return i;
			}
		}
		return -1;
	}

	private static TypeTreeNodeStruct Insert(TypeTreeNodeStruct root, int index, ReadOnlySpan<TypeTreeNodeStruct> fields)
	{
		TypeTreeNodeStruct[] subNodes = new TypeTreeNodeStruct[root.Count + fields.Length];
		for (int i = 0; i < index; i++)
		{
			subNodes[i] = root[i];
		}
		fields.CopyTo(subNodes.AsSpan(index));
		for (int i = index; i < root.Count; i++)
		{
			subNodes[i + fields.Length] = root[i];
		}
		return new TypeTreeNodeStruct(root.TypeName, root.Name, root.Version, root.MetaFlag, subNodes);
	}

	private static bool ReadsExactly(TypeTreeObject asset, ReadOnlySpan<byte> assetData)
	{
		EndianSpanReader reader = new(assetData, asset.Collection.EndianType);
		try
		{
			asset.Read(ref reader);
		}
		catch (Exception)
		{
			// A layout that does not match the data usually runs past its end.
			return false;
		}
		return reader.Position == reader.Length;
	}

	/// <summary>
	/// A corrected pair of release and editor type trees.
	/// </summary>
	/// <param name="Release">The release tree, which matches the data of a player.</param>
	/// <param name="Editor">The editor tree, which is exported.</param>
	/// <param name="Description">What was added to the embedded trees, for the log.</param>
	private readonly record struct Layout(TypeTreeNodeStruct Release, TypeTreeNodeStruct Editor, string Description);
}
