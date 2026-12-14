using System.Runtime.CompilerServices;

// The MCP tests call the tool methods and replace the loaded game, the loader and the export runner, which are internal.
[assembly: InternalsVisibleTo("AssetRipper.GUI.Web.Tests")]
