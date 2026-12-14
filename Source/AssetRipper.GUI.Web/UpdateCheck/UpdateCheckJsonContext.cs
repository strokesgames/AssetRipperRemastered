using System.Text.Json.Serialization;

namespace AssetRipper.GUI.Web.UpdateCheck;

/// <summary>
/// Source-generated JSON metadata for reading the GitHub release list, so parsing needs no reflection under NativeAOT.
/// </summary>
[JsonSerializable(typeof(GitHubRelease[]))]
internal sealed partial class UpdateCheckJsonContext : JsonSerializerContext
{
}
