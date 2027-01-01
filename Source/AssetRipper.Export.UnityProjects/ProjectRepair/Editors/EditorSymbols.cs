namespace AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

/// <summary>
/// The symbols that a Unity editor defines for the scripts of a project.
/// </summary>
/// <remarks>
/// Decompiled code has no <c>#if</c>. The symbols matter for attributes and methods with <see cref="System.Diagnostics.ConditionalAttribute"/>.
/// </remarks>
internal static class EditorSymbols
{
	/// <summary>
	/// The releases that have a symbol like <c>UNITY_2022_3_OR_NEWER</c>: the major version with its first and its last minor version.
	/// </summary>
	/// <remarks>
	/// The last ones only count for editors that are newer than their major version. An editor always has the symbols up to its own version.
	/// </remarks>
	private static readonly (int Major, int FirstMinor, int LastMinor)[] Releases =
	[
		(5, 3, 6), (2017, 1, 4), (2018, 1, 4), (2019, 1, 4), (2020, 1, 3), (2021, 1, 3), (2022, 1, 3), (2023, 1, 3), (6000, 0, 7), (7000, 0, 0),
	];

	/// <summary>
	/// What the editors from 2021.3 to 6000.5 have in common for a new project, which is built for a desktop computer.
	/// </summary>
	private static readonly string[] CommonSymbols =
	[
		"DEBUG", "TRACE", "UNITY_ASSERTIONS", "UNITY_EDITOR", "UNITY_EDITOR_64", "UNITY_64", "UNITY_STANDALONE", "UNITY_INCLUDE_TESTS", "PLATFORM_STANDALONE", "PLATFORM_ARCH_64",
		"ENABLE_AR", "ENABLE_AUDIO", "ENABLE_CACHING", "ENABLE_CLOTH", "ENABLE_EVENT_QUEUE", "ENABLE_MICROPHONE", "ENABLE_MULTIPLE_DISPLAYS", "ENABLE_PHYSICS",
		"ENABLE_TEXTURE_STREAMING", "ENABLE_VIRTUALTEXTURING", "ENABLE_LZMA", "ENABLE_UNITYEVENTS", "ENABLE_VR", "ENABLE_WEBCAM", "ENABLE_UNITYWEBREQUEST", "ENABLE_WWW",
		"ENABLE_CLOUD_SERVICES", "ENABLE_CLOUD_SERVICES_ADS", "ENABLE_CLOUD_SERVICES_USE_WEBREQUEST", "ENABLE_CLOUD_SERVICES_CRASH_REPORTING",
		"ENABLE_CLOUD_SERVICES_PURCHASING", "ENABLE_CLOUD_SERVICES_ANALYTICS", "ENABLE_CLOUD_SERVICES_BUILD", "ENABLE_CLOUD_LICENSE", "ENABLE_EDITOR_HUB_LICENSE",
		"ENABLE_UNITY_GAME_SERVICES_ANALYTICS_SUPPORT", "ENABLE_WEBSOCKET_CLIENT", "ENABLE_DIRECTOR", "ENABLE_DIRECTOR_AUDIO", "ENABLE_DIRECTOR_TEXTURE",
		"ENABLE_MANAGED_JOBS", "ENABLE_MANAGED_TRANSFORM_JOBS", "ENABLE_MANAGED_ANIMATION_JOBS", "ENABLE_MANAGED_AUDIO_JOBS", "ENABLE_MANAGED_UNITYTLS",
		"INCLUDE_DYNAMIC_GI", "ENABLE_SCRIPTING_GC_WBARRIERS", "RENDER_SOFTWARE_CURSOR", "ENABLE_VIDEO", "ENABLE_ACCELERATOR_CLIENT_DEBUGGING", "ENABLE_RUNTIME_GI",
		"ENABLE_MOVIES", "ENABLE_NETWORK", "ENABLE_CRUNCH_TEXTURE_COMPRESSION", "ENABLE_PROFILER", "ENABLE_UNITY_COLLECTIONS_CHECKS", "ENABLE_BURST_AOT",
		"ENABLE_CUSTOM_RENDER_TEXTURE", "ENABLE_LOCALIZATION", "ENABLE_SPRITES", "ENABLE_TERRAIN", "ENABLE_TILEMAP", "ENABLE_TIMELINE", "ENABLE_LEGACY_INPUT_MANAGER",
		"TEXTCORE_1_0_OR_NEWER", "TEXTCORE_FONT_ENGINE_1_5_OR_NEWER", "CSHARP_7_OR_LATER", "CSHARP_7_3_OR_NEWER",
	];

	/// <summary>
	/// Gets the symbols.
	/// </summary>
	/// <param name="editor">The version of the editor.</param>
	/// <param name="usesNetFramework">Whether the project uses the .NET Framework instead of .NET Standard.</param>
	public static IReadOnlyList<string> Get(UnityVersion editor, bool usesNetFramework)
	{
		List<string> result = [$"UNITY_{editor.Major}_{editor.Minor}_{editor.Build}", $"UNITY_{editor.Major}_{editor.Minor}", $"UNITY_{editor.Major}"];
		foreach ((int major, int firstMinor, int lastMinor) in Releases)
		{
			int last = major < editor.Major ? lastMinor : major == editor.Major ? editor.Minor : -1;
			for (int minor = firstMinor; minor <= last; minor++)
			{
				result.Add($"UNITY_{major}_{minor}_OR_NEWER");
			}
		}
		result.AddRange(CommonSymbols);

		string system = OperatingSystem.IsWindows() ? "WIN" : OperatingSystem.IsMacOS() ? "OSX" : "LINUX";
		result.AddRange([$"UNITY_EDITOR_{system}", $"UNITY_STANDALONE_{system}", $"PLATFORM_STANDALONE_{system}"]);
		if (editor.Major < EditorReferences.FirstVersionWithNet)
		{
			result.Add("ENABLE_MONO");
			result.AddRange(usesNetFramework ? ["NET_4_6", "NET_UNITY_4_8"] : ["NET_STANDARD_2_0", "NET_STANDARD", "NET_STANDARD_2_1", "NETSTANDARD", "NETSTANDARD2_1"]);
		}
		return result;
	}
}
