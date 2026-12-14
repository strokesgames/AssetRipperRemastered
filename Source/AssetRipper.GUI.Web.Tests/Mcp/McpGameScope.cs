using AssetRipper.GUI.Web.MCP;
using AssetRipper.Processing;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Makes the MCP tools work on an in-memory game until disposed.
/// </summary>
/// <remarks>
/// The tools read a process-wide game, so every test that uses this runs under the "Mcp" parallel constraint key.
/// </remarks>
internal sealed class McpGameScope : IDisposable
{
	public McpGameScope(GameData? gameData)
	{
		McpGame.TestOverride = gameData;
	}

	public void Dispose()
	{
		McpGame.TestOverride = null;
	}
}
