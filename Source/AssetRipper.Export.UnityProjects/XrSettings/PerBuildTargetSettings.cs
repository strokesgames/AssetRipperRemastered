using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Enums;

namespace AssetRipper.Export.UnityProjects.XrSettings;

/// <summary>
/// The settings of a game that belong into one file of a VR package.
/// </summary>
/// <param name="Format">The format of the file.</param>
/// <param name="Platform">The platform of the game.</param>
/// <param name="Value">The settings for that platform.</param>
/// <param name="Parts">The other assets of the file.</param>
internal sealed record PerBuildTargetSettings(PerBuildTargetFormat Format, BuildTargetGroup Platform, IMonoBehaviour Value, IReadOnlyList<IMonoBehaviour> Parts);
