using ModelContextProtocol.Server;
using System.ComponentModel;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// MCP tools that describe the AssetRipperRemastered build.
/// </summary>
/// <remarks>
/// <see cref="BuildTools.GetVersion"/> keeps returning the AssetRipper assembly version (for example 2.0.0.0),
/// so clients that parse it keep working. This tool adds the Remastered release suffix and the commit.
/// </remarks>
[McpServerToolType]
public sealed class RemasteredBuildTools
{
	/// <summary>
	/// Returns the full AssetRipperRemastered version.
	/// </summary>
	[McpServerTool(ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false, Title = "Get Remastered Version")]
	[Description("Returns the full AssetRipperRemastered version: the AssetRipper version it is based on, the Remastered release suffix and the source commit, for example 2.0.0-remastered.1+<commit>.")]
	public static string GetRemasteredVersion() => RemasteredVersion.Current.InformationalVersion;
}
