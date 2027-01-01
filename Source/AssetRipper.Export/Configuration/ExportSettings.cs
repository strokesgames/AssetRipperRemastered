using AssetRipper.Import.Logging;

namespace AssetRipper.Export.Configuration;

public sealed record class ExportSettings
{
	/// <summary>
	/// The file format that audio clips get exported in. Recommended: Ogg
	/// </summary>
	public AudioExportFormat AudioExportFormat { get; set; } = AudioExportFormat.Default;

	/// <summary>
	/// The file format that images (like textures) get exported in.
	/// </summary>
	public ImageExportFormat ImageExportFormat { get; set; } = ImageExportFormat.Png;

	/// <summary>
	/// The file format that images (like textures) get exported in.
	/// </summary>
	public LightmapTextureExportFormat LightmapTextureExportFormat { get; set; } = LightmapTextureExportFormat.Yaml;

	/// <summary>
	/// How are MonoScripts exported? Recommended: Decompiled
	/// </summary>
	public ScriptExportMode ScriptExportMode { get; set; } = ScriptExportMode.Hybrid;

	/// <summary>
	/// The C# language version of decompiled scripts.
	/// </summary>
	public ScriptLanguageVersion ScriptLanguageVersion { get; set; } = ScriptLanguageVersion.AutoSafe;

	/// <summary>
	/// If true, type references in scripts are fully qualified.
	/// </summary>
	public bool ScriptTypesFullyQualified { get; set; } = false;

	/// <summary>
	/// If true, game scripts are exported as compile-safe shells. Types, inheritance, serialized fields and
	/// method signatures are kept, and method bodies are replaced with safe defaults. Independent of the script content level.
	/// </summary>
	public bool JustMakeItCompile { get; set; } = false;

	/// <summary>
	/// If true, scripts that belong to Unity packages are not exported. Instead, the packages are added to the
	/// package manifest and references point to the real package scripts. Independent of <see cref="JustMakeItCompile"/>.
	/// </summary>
	public bool RestorePackageScriptReferences { get; set; } = false;

	/// <summary>
	/// If true, the scripts of an exported project are compiled with the compiler of the installed Unity editor and repaired until they compile.
	/// </summary>
	public bool RepairExportedProject { get; set; } = false;

	/// <summary>
	/// If true, Unity opens a copy of the scripts after the repair. That runs the parts of the game that are made for the editor.
	/// Needs <see cref="RepairExportedProject"/> or a repair that was started by hand.
	/// </summary>
	public bool CheckRepairWithUnity { get; set; } = false;

	/// <summary>
	/// The folder of the Unity editor for the repair, or null to look for the one with the version of the project.
	/// </summary>
	/// <remarks>
	/// The settings page sends an empty text when nothing was entered.
	/// </remarks>
	public string? UnityEditorPath
	{
		get;
		set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
	}

	/// <summary>
	/// How to export shaders?
	/// </summary>
	public ShaderExportMode ShaderExportMode { get; set; } = ShaderExportMode.Dummy;

	/// <summary>
	/// If true, shaders made with Shader Graph are also reconstructed as Shader Graph assets where a reconstructor is available. Beta.
	/// Needs <see cref="ShaderExportMode.Decompile"/>.
	/// </summary>
	public bool EnableShaderGraphReconstruction { get; set; } = false;

	/// <summary>
	/// Should sprites be exported as a texture? Recommended: Native
	/// </summary>
	public SpriteExportMode SpriteExportMode { get; set; } = SpriteExportMode.Yaml;

	/// <summary>
	/// How are text assets exported?
	/// </summary>
	public TextExportMode TextExportMode { get; set; } = TextExportMode.Parse;

	/// <summary>
	/// If true, the GLB files of prefabs and scenes also have skinned meshes with their skeletons, blend shapes and animations.
	/// This only changes the export of primary content. A Unity project has all of that as separate assets.
	/// </summary>
	public bool IncludeCharactersInModels { get; set; } = false;

	public bool ExportUnreadableAssets { get; set; } = false;

	/// <summary>
	/// If true, the original texture extension (when available) will be preferred over the selected <see cref="ImageExportFormat"/>.
	/// </summary>
	public bool PreferOriginalTextureExtension { get; set; } = true;

	/// <summary>
	/// If true, textures stored in an HDR format, such as skies and reflection probes, are exported as EXR files when the
	/// selected <see cref="ImageExportFormat"/> cannot hold values above 1. All other textures are not affected.
	/// </summary>
	public bool ExportHdrTexturesAsExr { get; set; } = false;

	public bool SaveSettingsToDisk { get; set; }

	public string? LanguageCode { get; set; }

	/// <summary>
	/// If true, the program asks GitHub for the newest AssetRipperRemastered release when it starts and the web interface
	/// shows a notice when the running build is older.
	/// </summary>
	/// <remarks>
	/// Unlike the other settings that AssetRipperRemastered adds, this one defaults to true: an update notice that has to be
	/// switched on first would reach almost nobody. It only controls a background request and never changes what is loaded or exported.
	/// The <c>--no-update-check</c> command line switch turns the check off for one run regardless of this setting.
	/// </remarks>
	public bool CheckForUpdates { get; set; } = true;

	public void Log()
	{
		Logger.Info(LogCategory.General, $"{nameof(AudioExportFormat)}: {AudioExportFormat}");
		Logger.Info(LogCategory.General, $"{nameof(ImageExportFormat)}: {ImageExportFormat}");
		Logger.Info(LogCategory.General, $"{nameof(LightmapTextureExportFormat)}: {LightmapTextureExportFormat}");
		Logger.Info(LogCategory.General, $"{nameof(ScriptExportMode)}: {ScriptExportMode}");
		Logger.Info(LogCategory.General, $"{nameof(ScriptLanguageVersion)}: {ScriptLanguageVersion}");
		Logger.Info(LogCategory.General, $"{nameof(JustMakeItCompile)}: {JustMakeItCompile}");
		Logger.Info(LogCategory.General, $"{nameof(RestorePackageScriptReferences)}: {RestorePackageScriptReferences}");
		Logger.Info(LogCategory.General, $"{nameof(RepairExportedProject)}: {RepairExportedProject}");
		Logger.Info(LogCategory.General, $"{nameof(CheckRepairWithUnity)}: {CheckRepairWithUnity}");
		Logger.Info(LogCategory.General, $"{nameof(UnityEditorPath)}: {UnityEditorPath}");
		Logger.Info(LogCategory.General, $"{nameof(ShaderExportMode)}: {ShaderExportMode}");
		Logger.Info(LogCategory.General, $"{nameof(EnableShaderGraphReconstruction)}: {EnableShaderGraphReconstruction}");
		Logger.Info(LogCategory.General, $"{nameof(SpriteExportMode)}: {SpriteExportMode}");
		Logger.Info(LogCategory.General, $"{nameof(TextExportMode)}: {TextExportMode}");
		Logger.Info(LogCategory.General, $"{nameof(IncludeCharactersInModels)}: {IncludeCharactersInModels}");
		Logger.Info(LogCategory.General, $"{nameof(ExportUnreadableAssets)}: {ExportUnreadableAssets}");
		Logger.Info(LogCategory.General, $"{nameof(PreferOriginalTextureExtension)}: {PreferOriginalTextureExtension}");
		Logger.Info(LogCategory.General, $"{nameof(ExportHdrTexturesAsExr)}: {ExportHdrTexturesAsExr}");
		Logger.Info(LogCategory.General, $"{nameof(CheckForUpdates)}: {CheckForUpdates}");
	}
}
