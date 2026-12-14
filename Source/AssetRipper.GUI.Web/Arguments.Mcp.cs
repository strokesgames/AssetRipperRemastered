using Ookii.CommandLine;
using System.ComponentModel;

namespace AssetRipper.GUI.Web;

internal sealed partial class Arguments
{
	/// <summary>
	/// Whether the Remastered MCP tools are added to the <c>/mcp</c> endpoint.
	/// </summary>
	[CommandLineArgument("mcp-tools", DefaultValue = false)]
	[Description("If true, the /mcp endpoint also offers the AssetRipper Remastered tools for loading, inspecting and exporting games.")]
	public bool McpTools { get; set; }
}
