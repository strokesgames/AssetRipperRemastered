using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Files;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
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

	private static readonly UnityVersion Unity6000_0_79 = new(6000, 0, 79, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_1 = new(6000, 3, 1, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_24 = new(6000, 3, 24, UnityVersionType.Final, 1);
	private static readonly UnityVersion Unity6000_3_28 = new(6000, 3, 28, UnityVersionType.Final, 1);

	/// <summary>
	/// <c>adjustIOSFPSUsingThermalState</c> set and padded, then <c>thermalStateSeriousIOSFPS</c> 30 and <c>thermalStateCriticalIOSFPS</c> 15.
	/// </summary>
	private static readonly byte[] ThermalStateSettings = [1, 0, 0, 0, 30, 0, 0, 0, 15, 0, 0, 0];

	/// <summary>
	/// <c>metalUseMetalDisplayLink</c> cleared and padded, which 6000.3.11 and later write.
	/// </summary>
	private static readonly byte[] MetalUseMetalDisplayLink = [0, 0, 0, 0];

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
		byte[] data = Splice(PlayerSettingsFixtures.Unity6000_3_1, (MetalUseMetalDisplayLinkOffset, MetalUseMetalDisplayLink), (ThermalStateSettingsOffset, ThermalStateSettings));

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

	[Test]
	public async Task NewerUnity6000_3PlayerSettingsWithoutThermalStateSettingsIsStillRead()
	{
		byte[] data = Splice(PlayerSettingsFixtures.Unity6000_3_1, (MetalUseMetalDisplayLinkOffset, MetalUseMetalDisplayLink));

		PlayerSettingsValues values = Read(Unity6000_3_24, data);
		using (Assert.Multiple())
		{
			await Assert.That(values.HasEditorThermalStateSettings).IsFalse()
				.Because("the thermal state settings are only used when the data has them");
			await Assert.That(values.ProductName).IsEqualTo("RecoveryCorpus");
			await Assert.That(values.AllowedHttpConnections).IsEqualTo(3);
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
	/// Inserts byte ranges into <paramref name="data"/>. The offsets refer to the original data and must be in descending order.
	/// </summary>
	private static byte[] Splice(byte[] data, params (int Offset, byte[] Bytes)[] insertions)
	{
		List<byte> result = [.. data];
		foreach ((int offset, byte[] bytes) in insertions)
		{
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
