namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Static knowledge about which assemblies belong to Unity packages and third-party libraries.
/// </summary>
/// <remarks>
/// This only decides which package an assembly comes from and which version is a sensible default.
/// GUIDs are never taken from here: they come from package files (see <see cref="PackageScriptIndex"/>).
/// </remarks>
public static class KnownPackageCatalog
{
	private static readonly Dictionary<string, string> PackagesByAssembly = new(StringComparer.Ordinal)
	{
		["Cinemachine"] = "com.unity.cinemachine",
		["Unity.Cinemachine"] = "com.unity.cinemachine",
		["Unity.InputSystem"] = "com.unity.inputsystem",
		["Unity.InputSystem.ForUI"] = "com.unity.inputsystem",
		["Unity.Timeline"] = "com.unity.timeline",
		["Unity.Postprocessing.Runtime"] = "com.unity.postprocessing",
		["Unity.RenderPipelines.Core.Runtime"] = "com.unity.render-pipelines.core",
		["Unity.RenderPipelines.Core.Runtime.Shared"] = "com.unity.render-pipelines.core",
		["Unity.RenderPipelines.Core.ShaderLibrary"] = "com.unity.render-pipelines.core",
		["Unity.RenderPipelines.GPUDriven.Runtime"] = "com.unity.render-pipelines.core",
		["Unity.RenderPipelines.Universal.Runtime"] = "com.unity.render-pipelines.universal",
		["Unity.RenderPipelines.Universal.Shaders"] = "com.unity.render-pipelines.universal",
		["Unity.RenderPipelines.Universal.Config.Runtime"] = "com.unity.render-pipelines.universal-config",
		["Unity.RenderPipeline.Universal.ShaderLibrary"] = "com.unity.render-pipelines.universal",
		["Unity.RenderPipelines.Universal.2D.Runtime"] = "com.unity.render-pipelines.universal",
		["Unity.RenderPipelines.HighDefinition.Runtime"] = "com.unity.render-pipelines.high-definition",
		["Unity.RenderPipelines.HighDefinition.Config.Runtime"] = "com.unity.render-pipelines.high-definition-config",
		["Unity.RenderPipelines.ShaderGraph.ShaderGraphLibrary"] = "com.unity.shadergraph",
		["Unity.VisualEffectGraph.Runtime"] = "com.unity.visualeffectgraph",
		["Unity.Addressables"] = "com.unity.addressables",
		["Unity.ResourceManager"] = "com.unity.addressables",
		["Unity.ScriptableBuildPipeline"] = "com.unity.scriptablebuildpipeline",
		["Unity.XR.Interaction.Toolkit"] = "com.unity.xr.interaction.toolkit",
		["Unity.XR.Management"] = "com.unity.xr.management",
		["Unity.XR.CoreUtils"] = "com.unity.xr.core-utils",
		["Unity.XR.OpenXR"] = "com.unity.xr.openxr",
		["Unity.Mathematics"] = "com.unity.mathematics",
		["Unity.Burst"] = "com.unity.burst",
		["Unity.Collections"] = "com.unity.collections",
		["Unity.Splines"] = "com.unity.splines",
		["Unity.AI.Navigation"] = "com.unity.ai.navigation",
		["Unity.Localization"] = "com.unity.localization",
		["Unity.Netcode.Runtime"] = "com.unity.netcode.gameobjects",
		["Unity.Animation.Rigging"] = "com.unity.animation.rigging",
		["Unity.2D.Animation.Runtime"] = "com.unity.2d.animation",
		["Unity.2D.SpriteShape.Runtime"] = "com.unity.2d.spriteshape",
		["Unity.2D.PixelPerfect"] = "com.unity.2d.pixel-perfect",
		["Unity.2D.Tilemap.Extras"] = "com.unity.2d.tilemap.extras",
		["Unity.ProBuilder"] = "com.unity.probuilder",
		["Unity.ProBuilder.Csg"] = "com.unity.probuilder",
		["Unity.ProBuilder.KdTree"] = "com.unity.probuilder",
		["Unity.ProBuilder.Poly2Tri"] = "com.unity.probuilder",
		["Unity.ProBuilder.Stl"] = "com.unity.probuilder",
		["Unity.Formats.Fbx.Runtime"] = "com.unity.formats.fbx",
		["Unity.VisualScripting.Core"] = "com.unity.visualscripting",
		["Unity.VisualScripting.Flow"] = "com.unity.visualscripting",
		["Unity.VisualScripting.State"] = "com.unity.visualscripting",
		["Unity.Recorder"] = "com.unity.recorder",
		["Newtonsoft.Json"] = "com.unity.nuget.newtonsoft-json",
		["Purchasing.Common"] = "com.unity.purchasing",
		["UnityEngine.Purchasing"] = "com.unity.purchasing",
		["UnityEngine.Advertisements"] = "com.unity.ads",
		["Unity.Advertisement.IosSupport"] = "com.unity.ads.ios-support",
		["Unity.Analytics.DataPrivacy"] = "com.unity.analytics",
		["UnityEngine.SpatialTracking"] = "com.unity.xr.legacyinputhelpers",
		["UnityEngine.XR.LegacyInputHelpers"] = "com.unity.xr.legacyinputhelpers",
		["UnityEngine.TestRunner"] = "com.unity.test-framework",
		["Unity.Collections.LowLevel.ILSupport"] = "com.unity.collections",
		["Unity.Burst.Unsafe"] = "com.unity.burst",
		["Unity.Entities"] = "com.unity.entities",
		["Unity.Transforms"] = "com.unity.entities",
		["Unity.Jobs"] = "com.unity.jobs",
		["Unity.XR.Oculus"] = "com.unity.xr.oculus",
		["Unity.XR.ARFoundation"] = "com.unity.xr.arfoundation",
		["Unity.XR.ARSubsystems"] = "com.unity.xr.arfoundation",
		["Unity.Polybrush"] = "com.unity.polybrush",
		["Unity.Notifications.Android"] = "com.unity.mobile.notifications",
		["Unity.Notifications.iOS"] = "com.unity.mobile.notifications",
		["Unity.Notifications.Unified"] = "com.unity.mobile.notifications",
	};

	/// <summary>
	/// Packages with many assemblies that share a name prefix.
	/// </summary>
	private static readonly (string Prefix, string Package)[] PackagesByAssemblyPrefix =
	[
		("Unity.InputSystem", "com.unity.inputsystem"),
		("UnityEngine.Purchasing.", "com.unity.purchasing"),
		("Unity.Services.Core", "com.unity.services.core"),
		("Unity.Services.Authentication", "com.unity.services.authentication"),
		("Unity.Services.Analytics", "com.unity.services.analytics"),
		("Unity.Services.CloudSave", "com.unity.services.cloudsave"),
		("Unity.Services.Lobbies", "com.unity.services.lobby"),
		("Unity.Services.Relay", "com.unity.services.relay"),
		("Unity.RemoteConfig", "com.unity.remote-config"),
		("Unity.Netcode.", "com.unity.netcode.gameobjects"),
		("Unity.Networking.Transport", "com.unity.transport"),
		("Unity.Localization", "com.unity.localization"),
		("Unity.XR.Interaction.Toolkit", "com.unity.xr.interaction.toolkit"),
		("Unity.XR.Hands", "com.unity.xr.hands"),
		("Unity.XR.OpenXR", "com.unity.xr.openxr"),
		("Unity.XR.Management", "com.unity.xr.management"),
		("Unity.Entities.Graphics", "com.unity.entities.graphics"),
		("Unity.Entities.", "com.unity.entities"),
		("Unity.Physics", "com.unity.physics"),
		("Unity.VisualScripting.", "com.unity.visualscripting"),
		("Unity.Splines", "com.unity.splines"),
		("Unity.Animation.Rigging", "com.unity.animation.rigging"),
	];

	private static readonly string[] ThirdPartyPrefixes =
	[
		"DOTween", "DemiLib", "Photon", "PhotonUnityNetworking", "PhotonRealtime", "PlayFab", "com.rlabrecque.steamworks.net",
		"Facepunch.Steamworks", "FMODUnity", "AK.Wwise", "AkSoundEngine", "Oculus.", "Meta.XR", "OVR", "Rewired", "Mirror",
		"FishNet", "Sirenix.", "UniTask", "Zenject", "Cysharp.", "MessagePack", "protobuf-net", "Google.Protobuf", "Firebase.",
		"GooglePlayGames", "I2Localization", "spine-unity", "Spine.", "AstarPathfindingProject", "Opsive.", "NaughtyAttributes",
		"LeanTween", "ES3", "EasySave", "Rewired_Core", "KinematicCharacterController", "Obi", "Dreamteck",
	];

	private static readonly string[] FrameworkPrefixes = ["System.", "Mono.", "Microsoft.", "UnityScript.", "Boo.Lang"];
	private static readonly HashSet<string> FrameworkNames = new(StringComparer.Ordinal) { "System", "mscorlib", "netstandard", "UnityScript", "Boo" };

	/// <summary>
	/// Every package this catalog maps assemblies to.
	/// </summary>
	public static IEnumerable<string> AllPackageNames => PackagesByAssembly.Values
		.Concat(PackagesByAssemblyPrefix.Select(p => p.Package))
		.Append("com.unity.ugui")
		.Append("com.unity.textmeshpro")
		.Distinct(StringComparer.Ordinal)
		.Order(StringComparer.Ordinal);

	/// <summary>
	/// Package samples are imported into the project's Assets folder, so their assemblies are game code even when named like the package.
	/// </summary>
	public static bool IsPackageSample(string assemblyName)
	{
		return assemblyName.Contains(".Samples", StringComparison.Ordinal)
			|| assemblyName.Contains(".Sample.", StringComparison.Ordinal)
			|| assemblyName.EndsWith(".Sample", StringComparison.Ordinal);
	}

	/// <summary>
	/// Gets the Unity package that provides an assembly, or null if the assembly is not known to belong to a package.
	/// </summary>
	public static string? GetPackageName(string assemblyName, UnityVersion version)
	{
		if (IsPackageSample(assemblyName))
		{
			return null;
		}
		switch (assemblyName)
		{
			case "Unity.TextMeshPro":
				// TextMeshPro became part of uGUI 2.0 in Unity 2023.2.
				return version.GreaterThanOrEquals(2023, 2) ? "com.unity.ugui" : "com.unity.textmeshpro";
			case "UnityEngine.UI":
				// Before 2019.2, uGUI was an engine extension with its own DLL GUID, which the reference assembly list handles.
				return version.GreaterThanOrEquals(2019, 2) ? "com.unity.ugui" : null;
		}
		if (PackagesByAssembly.TryGetValue(assemblyName, out string? package))
		{
			return package;
		}
		foreach ((string prefix, string prefixPackage) in PackagesByAssemblyPrefix)
		{
			if (assemblyName.StartsWith(prefix, StringComparison.Ordinal))
			{
				return prefixPackage;
			}
		}
		return null;
	}

	/// <summary>
	/// Assemblies named like Unity packages, which may belong to a package this catalog does not know.
	/// </summary>
	public static bool LooksLikeUnityPackage(string assemblyName)
	{
		return assemblyName.StartsWith("Unity.", StringComparison.Ordinal)
			|| (assemblyName.StartsWith("UnityEngine.", StringComparison.Ordinal) && !assemblyName.EndsWith("Module", StringComparison.Ordinal));
	}

	public static bool IsKnownThirdParty(string assemblyName)
	{
		foreach (string prefix in ThirdPartyPrefixes)
		{
			if (assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	public static bool IsFramework(string assemblyName)
	{
		if (FrameworkNames.Contains(assemblyName))
		{
			return true;
		}
		foreach (string prefix in FrameworkPrefixes)
		{
			if (assemblyName.StartsWith(prefix, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// Packages that ship with the editor, so their version is determined by the Unity version.
	/// </summary>
	public static bool IsEditorBundled(string packageName, UnityVersion version)
	{
		return packageName switch
		{
			"com.unity.ugui" => version.GreaterThanOrEquals(2019, 2),
			"com.unity.render-pipelines.core" or "com.unity.render-pipelines.universal" or "com.unity.render-pipelines.high-definition"
				or "com.unity.shadergraph" or "com.unity.visualeffectgraph" or "com.unity.render-pipelines.universal-config"
				or "com.unity.render-pipelines.high-definition-config" => version.GreaterThanOrEquals(2021, 2),
			_ => false,
		};
	}

	/// <summary>
	/// A sensible default version, used when the game provides no better evidence.
	/// </summary>
	/// <remarks>
	/// These are released versions that are compatible with the given Unity version. They are reported as inferred.
	/// </remarks>
	public static string? GetDefaultVersion(string packageName, UnityVersion version, string? assemblyName)
	{
		(int Major, int Minor, string Version)[]? table = packageName switch
		{
			"com.unity.ugui" => [(2023, 2, "2.0.0"), (2019, 2, "1.0.0")],
			"com.unity.textmeshpro" => [(2020, 1, "3.0.6"), (2019, 1, "2.1.6"), (2018, 3, "1.4.1")],
			"com.unity.timeline" => [(2023, 1, "1.8.7"), (2022, 1, "1.7.7"), (2021, 1, "1.6.5"), (2020, 1, "1.4.8"), (2019, 1, "1.2.6")],
			"com.unity.cinemachine" => assemblyName == "Unity.Cinemachine"
				? [(2022, 3, "3.1.2")]
				: [(2022, 1, "2.10.3"), (2020, 1, "2.8.9"), (2018, 4, "2.6.17")],
			"com.unity.inputsystem" => [(2023, 1, "1.11.2"), (2021, 1, "1.7.0"), (2019, 4, "1.4.4")],
		"com.unity.purchasing" => [(2021, 3, "4.9.3"), (2020, 3, "4.8.0")],
		"com.unity.ads" => [(2021, 3, "4.4.2"), (2019, 4, "3.7.5")],
		"com.unity.analytics" => [(2019, 4, "3.6.12")],
		"com.unity.xr.legacyinputhelpers" => [(2019, 4, "2.1.12")],
		"com.unity.test-framework" => [(2023, 2, "1.4.5"), (2019, 4, "1.1.33")],
		"com.unity.visualscripting" => [(2021, 3, "1.9.4")],
			"com.unity.postprocessing" => [(2020, 1, "3.4.0"), (2019, 1, "3.2.2")],
			"com.unity.nuget.newtonsoft-json" => [(2020, 1, "3.2.1"), (2018, 4, "2.0.2")],
			"com.unity.render-pipelines.core" or "com.unity.render-pipelines.universal" or "com.unity.render-pipelines.high-definition" or "com.unity.shadergraph"
				=> [(6000, 0, "17.0.4"), (2023, 2, "16.0.6"), (2022, 1, "14.0.11"), (2021, 1, "12.1.15"), (2020, 1, "10.10.1"), (2019, 3, "7.7.1")],
			"com.unity.mathematics" => [(2020, 1, "1.2.6")],
			"com.unity.burst" => [(2022, 1, "1.8.18"), (2020, 1, "1.6.6")],
			"com.unity.collections" => [(2020, 1, "1.2.4")],
			"com.unity.addressables" => [(2023, 1, "2.2.2"), (2021, 1, "1.21.21"), (2019, 4, "1.19.19")],
			"com.unity.ai.navigation" => [(2022, 1, "1.1.5")],
			"com.unity.splines" => [(2022, 1, "2.6.1")],
			_ => null,
		};
		if (table is null)
		{
			return null;
		}
		foreach ((int major, int minor, string packageVersion) in table)
		{
			if (version.GreaterThanOrEquals((ushort)major, (ushort)minor))
			{
				return packageVersion;
			}
		}
		return null;
	}
}
