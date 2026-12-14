namespace AssetRipper.Export.UnityProjects.Project;

/// <summary>
/// Adjusts the default package manifest to the built-in modules of Unity 7.
/// </summary>
/// <remarks>
/// Unity 7 no longer ships com.unity.modules.vr, so a manifest that lists it cannot be resolved.
/// The added modules are the ones a Unity 7 project lists that the default manifest does not; several were split out of modules
/// that older projects list, so without them a project would lose engine features it had before.
/// All of them ship with 7000.0.0a23. Manifests for earlier versions are unchanged.
/// </remarks>
internal static class Unity7PackageModules
{
	private const ushort FirstUnity7Version = 7000;
	private const string ModuleVersion = "1.0.0";

	private static readonly string[] RemovedModules =
	[
		"com.unity.modules.vr",
	];

	private static readonly string[] AddedModules =
	[
		"com.unity.modules.accessibility",
		"com.unity.modules.adaptiveperformance",
		"com.unity.modules.animationcore",
		"com.unity.modules.localizationruntime",
		"com.unity.modules.openimagedenoise",
		"com.unity.modules.physicscore2d",
		"com.unity.modules.smartstrings",
		"com.unity.modules.spritemask",
		"com.unity.modules.tetgen",
		"com.unity.modules.timelinefoundation",
		"com.unity.modules.vectorgraphics",
	];

	/// <summary>
	/// Removes the modules Unity 7 no longer ships and adds the ones it lists by default, when <paramref name="version"/> is Unity 7 or later.
	/// </summary>
	/// <returns>The same manifest, for chaining.</returns>
	public static PackageManifest Apply(PackageManifest manifest, UnityVersion version)
	{
		if (version.LessThan(FirstUnity7Version))
		{
			return manifest;
		}
		foreach (string module in RemovedModules)
		{
			manifest.Dependencies.Remove(module);
		}
		foreach (string module in AddedModules)
		{
			manifest.Dependencies.TryAdd(module, ModuleVersion);
		}
		return manifest;
	}
}
