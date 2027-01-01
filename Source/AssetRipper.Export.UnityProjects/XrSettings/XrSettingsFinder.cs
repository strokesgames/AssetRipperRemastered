using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Metadata;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Enums;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// Finds the settings of the VR packages in a game.
/// </summary>
internal sealed class XrSettingsFinder
{
	/// <summary>
	/// The field of the player settings with the assets that a player loads before the first scene.
	/// </summary>
	private const string PreloadedAssetsField = "preloadedAssets";

	private readonly PackageRestorationPlan plan;
	private readonly List<IMonoBehaviour> behaviours = [];
	private readonly HashSet<IUnityObjectBase> preloaded = [];

	public XrSettingsFinder(GameBundle bundle, PackageRestorationPlan plan)
	{
		this.plan = plan;
		foreach (IUnityObjectBase asset in bundle.FetchAssets())
		{
			if (asset is IMonoBehaviour monoBehaviour)
			{
				behaviours.Add(monoBehaviour);
			}
			else if (asset is TypeTreeObject { IsPlayerSettings: true } playerSettings
				&& playerSettings.ReleaseFields.TryGetField(PreloadedAssetsField, out SerializableValue field))
			{
				foreach (IPPtr pptr in GetPointers(field))
				{
					if (playerSettings.Collection.TryGetAsset(pptr.FileID, pptr.PathID, out IUnityObjectBase? preloadedAsset))
					{
						preloaded.Add(preloadedAsset);
					}
				}
			}
		}
	}

	/// <summary>
	/// Finds the assets of one file.
	/// </summary>
	/// <returns>The settings, or null if the game has none or if they have to stay as they are. The reason is logged.</returns>
	public PerBuildTargetSettings? Find(PerBuildTargetFormat format)
	{
		List<IMonoBehaviour> values = behaviours.Where(format.IsValue).Where(IsFree).ToList();
		if (values.Count == 0)
		{
			return null;
		}
		if (!plan.IsRestored(format.AssemblyName))
		{
			// The game's own assembly has only the runtime part of the package, which knows nothing about the file.
			return null;
		}
		string? version = GetInstalledVersion(format.PackageName);
		if (version is null || !format.IsKnownVersion(version))
		{
			Warn(format, $"the format of {format.PackageName} {version ?? "in an unknown version"} is not known");
			return null;
		}
		IMonoBehaviour? value = FindUsed(values);
		if (value is null)
		{
			Warn(format, $"the game has {values.Count} of them and it is not clear which one it uses");
			return null;
		}
		if (!TryGetPlatform(value, out BuildTargetGroup platform))
		{
			Warn(format, $"the platform {value.Collection.Platform} is not supported");
			return null;
		}
		List<IMonoBehaviour> parts = GetParts(format, value).ToList();
		if (parts.Count == 0 && format.IsUpgraded)
		{
			Warn(format, "they have no list of loaders");
			return null;
		}
		if (format.IsUpgraded)
		{
			// The package would replace these as well, and with them the file of the used ones.
			foreach (IMonoBehaviour other in values.Where(v => v != value))
			{
				parts.Add(other);
				parts.AddRange(GetParts(format, other));
			}
		}
		return new PerBuildTargetSettings(format, platform, value, parts.Distinct().Where(p => p != value).ToList());
	}

	/// <summary>
	/// Finds the one asset of a class that the game uses.
	/// </summary>
	/// <returns>The asset, or null if the game has none or if it is not clear which one it uses. The reason is logged.</returns>
	public IMonoBehaviour? FindSingle(string assemblyName, string @namespace, string className)
	{
		if (!plan.IsRestored(assemblyName))
		{
			return null;
		}
		List<IMonoBehaviour> values = behaviours
			.Where(b => b.ScriptP is IMonoScript script && script.ClassName_R == className && script.Namespace == @namespace && script.GetAssemblyNameFixed() == assemblyName)
			.Where(IsFree)
			.ToList();
		IMonoBehaviour? value = FindUsed(values);
		if (value is null && values.Count > 0)
		{
			Logger.Warning(LogCategory.Export, $"The project does not name its {className}, because the game has {values.Count} of them and it is not clear which one it uses. Choose one in XR Plug-in Management in the project settings.");
		}
		return value;
	}

	private IMonoBehaviour? FindUsed(List<IMonoBehaviour> values)
	{
		if (values.Count == 1)
		{
			return values[0];
		}
		List<IMonoBehaviour> used = values.Where(preloaded.Contains).ToList();
		return used.Count == 1 ? used[0] : null;
	}

	/// <summary>
	/// The assets that belong into the same file as the settings.
	/// </summary>
	private static IEnumerable<IMonoBehaviour> GetParts(PerBuildTargetFormat format, IMonoBehaviour value)
	{
		SerializableStructure? structure = value.LoadStructure();
		if (structure is null || !structure.TryGetField(format.PartsField, out SerializableValue field))
		{
			yield break;
		}
		foreach (IPPtr pptr in GetPointers(field))
		{
			if (value.Collection.TryGetAsset(pptr.FileID, pptr.PathID, out IMonoBehaviour? part) && IsFree(part))
			{
				yield return part;
			}
		}
	}

	/// <summary>
	/// The references in a field that has one or an array of them.
	/// </summary>
	private static IEnumerable<IPPtr> GetPointers(SerializableValue field)
	{
		return field.CValue switch
		{
			IPPtr pointer => [pointer],
			IUnityAssetBase[] array => array.OfType<IPPtr>(),
			_ => [],
		};
	}

	/// <summary>
	/// Whether an asset is not a component and does not belong to the file of another asset.
	/// </summary>
	private static bool IsFree(IMonoBehaviour asset)
	{
		return !asset.IsComponentOnGameObject() && (asset.MainAsset is null || asset.MainAsset == asset);
	}

	/// <summary>
	/// The version that the Package Manager installs: the highest one that the manifest or a restored package asks for.
	/// </summary>
	private string? GetInstalledVersion(string packageName)
	{
		string? result = null;
		foreach (PackageDecision decision in plan.Decisions.Where(d => d.Restored))
		{
			string? version;
			if (decision.PackageName == packageName)
			{
				version = decision.InManifest ? decision.Version : null;
			}
			else
			{
				version = decision.Dependencies.GetValueOrDefault(packageName);
			}
			if (version is not null && (result is null || PackageScriptIndex.ComparePackageVersions(version, result) > 0))
			{
				result = version;
			}
		}
		return result;
	}

	private static bool TryGetPlatform(IMonoBehaviour value, out BuildTargetGroup platform)
	{
		try
		{
			platform = BuildTargetGroup.FromBuildTarget(value.Collection.Platform);
		}
		catch (NotSupportedException)
		{
			platform = BuildTargetGroup.Unknown;
		}
		return platform is not BuildTargetGroup.Unknown;
	}

	private static void Warn(PerBuildTargetFormat format, string reason)
	{
		Logger.Warning(LogCategory.Export, $"The {format.ValueClassName} are exported as in the game, because {reason}. Unity may replace them when the project is opened. Check XR Plug-in Management in the project settings then.");
	}
}
