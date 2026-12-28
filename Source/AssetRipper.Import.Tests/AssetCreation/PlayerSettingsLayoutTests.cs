using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Import.Structure.Assembly.TypeTrees;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Import.Tests.AssetCreation;

/// <summary>
/// Unity 6 PlayerSettings, read with the release fields that the embedded type trees lack.
/// </summary>
/// <remarks>
/// The expected values come from the corpus project's <c>ProjectSettings.asset</c>, written by the same editor.
/// </remarks>
internal class PlayerSettingsLayoutTests
{
	private const int PlayerSettingsClassID = 129;

	/// <summary>
	/// The offset of <c>captureStartupLogsBaked</c> in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int CaptureStartupLogsBakedOffset = 832;

	/// <summary>
	/// The offset after <c>preserveFramebufferAlpha</c> in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int ThermalStateSettingsOffset = 356;

	/// <summary>
	/// The offset after <c>metalFramebufferOnly</c> and its alignment in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int MetalUseMetalDisplayLinkOffset = 504;

	/// <summary>
	/// The offset of <c>m_HolographicTrackingLossScreen</c>, a 12-byte reference, in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int HolographicTrackingLossScreenOffset = 228;

	/// <summary>
	/// The offset of <c>m_HolographicPauseOnTrackingLoss</c>, which is followed by two Xbox flags and an alignment, in
	/// <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int HolographicPauseOnTrackingLossOffset = 652;

	/// <summary>
	/// The offset of <c>isWsaHolographicRemotingEnabled</c>, padded to four bytes, in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int WsaHolographicRemotingOffset = 660;

	/// <summary>
	/// The offset after <c>windowsGamepadBackendHint</c> in <see cref="PlayerSettingsFixtures.Unity6000_3_1"/>.
	/// </summary>
	private const int EnableDirectStorageOffset = 720;

	private static readonly UnityVersion Unity6000_0_79 = new(6000, 0, 79, UnityVersionType.Final, 1);
	/// <summary>
	/// A release of 6000.0 that the type trees will not reach, so it always counts as newer than them.
	/// </summary>
	private static readonly UnityVersion Unity6000_0_999 = new(6000, 0, 999, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_1 = new(6000, 3, 1, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_24 = new(6000, 3, 24, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_28 = new(6000, 3, 28, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_4_12 = new(6000, 4, 12, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_4_13 = new(6000, 4, 13, UnityVersionType.Final, 1);

	/// <summary>
	/// <c>adjustIOSFPSUsingThermalState</c> set and padded, then <c>thermalStateSeriousIOSFPS</c> 30 and <c>thermalStateCriticalIOSFPS</c> 15.
	/// </summary>
	private static readonly byte[] ThermalStateSettings = [1, 0, 0, 0, 30, 0, 0, 0, 15, 0, 0, 0];

	/// <summary>
	/// <c>metalUseMetalDisplayLink</c> cleared and padded, which 6000.3.11 and later write.
	/// </summary>
	private static readonly byte[] MetalUseMetalDisplayLink = [0, 0, 0, 0];

	/// <summary>
	/// <c>xboxOneDisableKinectGpuReservation</c> and <c>xboxOneEnable7thCore</c> set and padded, without the holographic flag before them.
	/// </summary>
	private static readonly byte[] XboxFlagsWithoutHolographicFlag = [1, 1, 0, 0];

	/// <summary>
	/// <c>enableDirectStorage</c> cleared and padded, which 6000.4.1 and later write.
	/// </summary>
	private static readonly byte[] EnableDirectStorage = [0, 0, 0, 0];

	[Test]
	public async Task Unity6000_3PlayerSettingsReadsTheLastFieldFromTheEndOfTheObject()
	{
		PlayerSettingsValues values = Read(Unity6000_3_1, PlayerSettingsFixtures.Unity6000_3_1);
		using (Assert.Multiple())
		{
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3)
				.Because("allowedHttpConnections is the last field, so it is read from the last four bytes");
			await Assert.That(values.EditorAllowedHttpConnections).IsEqualTo(3)
				.Because("the editor fields are what ProjectSettings.asset is exported from");
			await Assert.That(values.InsecureHttpOption).IsEqualTo(0);
			await Assert.That(values.CaptureStartupLogsBaked).IsFalse();
			await Assert.That(values.VulkanDenyFilterCount).IsEqualTo(0);
			await Assert.That(values.VulkanAllowFilterCount).IsEqualTo(0);
			await Assert.That(values.CompanyName).IsEqualTo("SampleStudio");
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.DefaultScreenWidth).IsEqualTo(1920);
			await Assert.That(values.DefaultScreenHeight).IsEqualTo(1080);
			await Assert.That(values.ActiveColorSpace).IsEqualTo(0);
			await Assert.That(values.ActiveInputHandler).IsEqualTo(0);
			await Assert.That(values.BundleVersion).IsEqualTo("1.0.0");
			await Assert.That(values.QualitySettingsNames).IsEquivalentTo(["Very Low", "Low", "Medium", "High", "Very High", "Ultra"]);
		}
	}

	[Test]
	public async Task SetReleaseOnlyFlagIsReadBeforeTheVulkanFilterLists()
	{
		byte[] data = PlayerSettingsFixtures.Unity6000_3_1;
		data[CaptureStartupLogsBakedOffset] = 1;

		PlayerSettingsValues values = Read(Unity6000_3_1, data);
		using (Assert.Multiple())
		{
			await Assert.That(values.CaptureStartupLogsBaked).IsTrue();
			await Assert.That(values.VulkanDenyFilterCount).IsEqualTo(0)
				.Because("the flag must not be read as the size of the deny list");
			await Assert.That(values.VulkanAllowFilterCount).IsEqualTo(0);
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3);
		}
	}

	[Test]
	public async Task Unity6000_0PlayerSettingsReadsTheReleaseOnlyFlag()
	{
		PlayerSettingsValues values = Read(Unity6000_0_79, PlayerSettingsFixtures.Unity6000_0_79);
		using (Assert.Multiple())
		{
			await Assert.That(values.HasCaptureStartupLogsBaked).IsTrue()
				.Because("the release-only flag sits between insecureHttpOption and androidVulkanDenyFilterList in Unity 6000.0 too");
			await Assert.That(values.CaptureStartupLogsBaked).IsFalse();
			await Assert.That(values.VulkanDenyFilterCount).IsEqualTo(0);
			await Assert.That(values.VulkanAllowFilterCount).IsEqualTo(0);
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.DefaultScreenWidth).IsEqualTo(1920);
		}
	}

	[Test]
	public async Task NewerUnity6000_3PlayerSettingsReadsTheThermalStateSettings()
	{
		byte[] data = Splice(PlayerSettingsFixtures.Unity6000_3_1, (MetalUseMetalDisplayLinkOffset, 0, MetalUseMetalDisplayLink), (ThermalStateSettingsOffset, 0, ThermalStateSettings));

		PlayerSettingsValues values = Read(Unity6000_3_28, data);
		using (Assert.Multiple())
		{
			await Assert.That(values.EditorAdjustIOSFPSUsingThermalState).IsTrue()
				.Because("the thermal state settings are exported with the editor fields");
			await Assert.That(values.EditorThermalStateSeriousIOSFPS).IsEqualTo(30);
			await Assert.That(values.EditorThermalStateCriticalIOSFPS).IsEqualTo(15);
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.BundleVersion).IsEqualTo("1.0.0");
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3);
		}
	}

	/// <summary>
	/// The trees have the iOS thermal state settings in the releases of 6000.3 that store them, so nothing is guessed there anymore.
	/// </summary>
	[Test]
	[Arguments("6000.3.20f1", false)]
	[Arguments("6000.3.21f1", true)]
	[Arguments("6000.3.24f1", true)]
	public async Task TheTreesKnowWhichReleasesHaveTheThermalStateSettings(string version, bool expected)
	{
		await Assert.That(TypeTreeNodeStruct.TryMakeFromTpk((ClassIDType)129, UnityVersion.Parse(version), out TypeTreeNodeStruct release, out _)).IsTrue();

		await Assert.That(Enumerable.Range(0, release.Count).Any(i => release[i].Name == "adjustIOSFPSUsingThermalState")).IsEqualTo(expected);
	}

	[Test]
	public async Task Unity6000_4PlayerSettingsReadsTheReleaseOnlyFlag()
	{
		PlayerSettingsValues values = Read(Unity6000_4_12, MakeUnity6000_4Data(withThermalStateSettings: false));
		using (Assert.Multiple())
		{
			await Assert.That(values.HasCaptureStartupLogsBaked).IsTrue();
			await Assert.That(values.HasEditorThermalStateSettings).IsFalse();
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.DefaultScreenWidth).IsEqualTo(1920)
				.Because("the 6000.4 layout has no holographic tracking loss screen before the screen size");
			await Assert.That(values.ActiveInputHandler).IsEqualTo(0);
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3);
		}
	}

	[Test]
	public async Task NewerUnity6000_4PlayerSettingsReadsTheThermalStateSettings()
	{
		PlayerSettingsValues values = Read(Unity6000_4_13, MakeUnity6000_4Data(withThermalStateSettings: true));
		using (Assert.Multiple())
		{
			await Assert.That(values.EditorAdjustIOSFPSUsingThermalState).IsTrue()
				.Because("6000.4.13f1 is newer than every 6000.4 release in the type trees, so the thermal state settings are tried");
			await Assert.That(values.EditorThermalStateSeriousIOSFPS).IsEqualTo(30);
			await Assert.That(values.EditorThermalStateCriticalIOSFPS).IsEqualTo(15);
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.DefaultScreenWidth).IsEqualTo(1920);
			await Assert.That(values.BundleVersion).IsEqualTo("1.0.0");
			await Assert.That(values.QualitySettingsNames).IsEquivalentTo(["Very Low", "Low", "Medium", "High", "Very High", "Ultra"]);
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3);
		}
	}

	[Test]
	public async Task Unity6000_4PlayerSettingsThatTheTypeTreesCoverIsNotGivenTheThermalStateSettings()
	{
		IUnityObjectBase asset = ReadAsset(Unity6000_4_12, MakeUnity6000_4Data(withThermalStateSettings: true));
		await Assert.That(asset).IsTypeOf<UnreadableObject>()
			.Because("the type trees have the layout of 6000.4.12f1, which has no thermal state settings");
	}

	[Test]
	public async Task NewerUnity6000_0PlayerSettingsWithoutThermalStateSettingsIsStillRead()
	{
		PlayerSettingsValues values = Read(Unity6000_0_999, PlayerSettingsFixtures.Unity6000_0_79);
		using (Assert.Multiple())
		{
			await Assert.That(values.HasEditorThermalStateSettings).IsFalse()
				.Because("the layout with the thermal state settings is tried first but does not read the data exactly");
			await Assert.That(values.HasCaptureStartupLogsBaked).IsTrue();
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.DefaultScreenWidth).IsEqualTo(1920);
		}
	}

	[Test]
	public async Task PlayerSettingsThatNoLayoutReadsExactlyStayUnreadable()
	{
		byte[] data = [.. PlayerSettingsFixtures.Unity6000_3_1, 1, 2, 3, 4, 5, 6, 7, 8];

		IUnityObjectBase asset = ReadAsset(Unity6000_3_1, data);
		await Assert.That(asset).IsTypeOf<UnreadableObject>();
	}

	private static PlayerSettingsValues Read(UnityVersion version, byte[] data)
	{
		IUnityObjectBase asset = ReadAsset(version, data);
		TypeTreeObject settings = asset as TypeTreeObject
			?? throw new InvalidOperationException($"PlayerSettings was read as {asset.GetType().Name}.");
		return new PlayerSettingsValues(settings.ReleaseFields, settings.EditorFields);
	}

	private static IUnityObjectBase ReadAsset(UnityVersion version, byte[] data)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(version);
		collection.SetLayout(version, BuildTarget.StandaloneWin64Player, TransferInstructionFlags.SerializeGameRelease);

		using BaseManager manager = new(_ => { });
		GameAssetFactory factory = new(manager);
		SerializedFile file = new SerializedFileBuilder().Build();
		return factory.ReadAsset(new AssetInfo(collection, 1, PlayerSettingsClassID), data, null, file)
			?? throw new InvalidOperationException("The factory returned no asset.");
	}

	/// <summary>
	/// The 6000.3.1f1 fixture in the layout of a Unity 6000.4 player.
	/// </summary>
	/// <remarks>
	/// Compared with 6000.3.1f1, the 6000.4 layout has no holographic settings and adds <c>metalUseMetalDisplayLink</c>
	/// and <c>enableDirectStorage</c>.
	/// </remarks>
	private static byte[] MakeUnity6000_4Data(bool withThermalStateSettings)
	{
		return Splice(PlayerSettingsFixtures.Unity6000_3_1,
			(EnableDirectStorageOffset, 0, EnableDirectStorage),
			(WsaHolographicRemotingOffset, 4, []),
			(HolographicPauseOnTrackingLossOffset, 4, XboxFlagsWithoutHolographicFlag),
			(MetalUseMetalDisplayLinkOffset, 0, MetalUseMetalDisplayLink),
			(ThermalStateSettingsOffset, 0, withThermalStateSettings ? ThermalStateSettings : []),
			(HolographicTrackingLossScreenOffset, 12, []));
	}

	/// <summary>
	/// Replaces byte ranges of <paramref name="data"/>: each edit removes <c>RemovedCount</c> bytes at <c>Offset</c> and
	/// inserts <c>Bytes</c> there. The offsets refer to the original data and must be in descending order.
	/// </summary>
	private static byte[] Splice(byte[] data, params (int Offset, int RemovedCount, byte[] Bytes)[] edits)
	{
		List<byte> result = [.. data];
		foreach ((int offset, int removedCount, byte[] bytes) in edits)
		{
			result.RemoveRange(offset, removedCount);
			result.InsertRange(offset, bytes);
		}
		return [.. result];
	}

	/// <summary>
	/// The values a test checks, copied out of the read structures.
	/// </summary>
	private sealed class PlayerSettingsValues
	{
		public PlayerSettingsValues(SerializableStructure release, SerializableStructure editor)
		{
			// Unity 6000.3 added allowedHttpConnections.
			AllowedHttpConnections = release.TryGetField("allowedHttpConnections", out SerializableValue allowed) ? allowed.AsInt32 : null;
			EditorAllowedHttpConnections = editor.TryGetField("allowedHttpConnections", out SerializableValue editorAllowed) ? editorAllowed.AsInt32 : null;
			InsecureHttpOption = release["insecureHttpOption"].AsInt32;
			HasCaptureStartupLogsBaked = release.ContainsField("captureStartupLogsBaked");
			CaptureStartupLogsBaked = HasCaptureStartupLogsBaked && release["captureStartupLogsBaked"].AsBoolean;
			VulkanDenyFilterCount = release["androidVulkanDenyFilterList"].AsAssetArray.Length;
			VulkanAllowFilterCount = release["androidVulkanAllowFilterList"].AsAssetArray.Length;
			CompanyName = release["companyName"].AsString.String;
			ProductName = release["productName"].AsString.String;
			DefaultScreenWidth = release["defaultScreenWidth"].AsInt32;
			DefaultScreenHeight = release["defaultScreenHeight"].AsInt32;
			ActiveColorSpace = release["m_ActiveColorSpace"].AsInt32;
			ActiveInputHandler = release["activeInputHandler"].AsInt32;
			BundleVersion = release["bundleVersion"].AsString.String;
			QualitySettingsNames = release["qualitySettingsNames"].AsStringArray.Select(name => name.String).ToArray();
			HasEditorThermalStateSettings = editor.ContainsField("adjustIOSFPSUsingThermalState");
			if (HasEditorThermalStateSettings)
			{
				EditorAdjustIOSFPSUsingThermalState = editor["adjustIOSFPSUsingThermalState"].AsBoolean;
				EditorThermalStateSeriousIOSFPS = editor["thermalStateSeriousIOSFPS"].AsInt32;
				EditorThermalStateCriticalIOSFPS = editor["thermalStateCriticalIOSFPS"].AsInt32;
			}
		}

		public int? AllowedHttpConnections { get; }
		public int? EditorAllowedHttpConnections { get; }
		public int InsecureHttpOption { get; }
		public bool HasCaptureStartupLogsBaked { get; }
		public bool CaptureStartupLogsBaked { get; }
		public int VulkanDenyFilterCount { get; }
		public int VulkanAllowFilterCount { get; }
		public string CompanyName { get; }
		public string ProductName { get; }
		public int DefaultScreenWidth { get; }
		public int DefaultScreenHeight { get; }
		public int ActiveColorSpace { get; }
		public int ActiveInputHandler { get; }
		public string BundleVersion { get; }
		public string[] QualitySettingsNames { get; }
		public bool HasEditorThermalStateSettings { get; }
		public bool EditorAdjustIOSFPSUsingThermalState { get; }
		public int EditorThermalStateSeriousIOSFPS { get; }
		public int EditorThermalStateCriticalIOSFPS { get; }
	}
}
