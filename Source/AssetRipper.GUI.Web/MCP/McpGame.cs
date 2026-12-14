using AssetRipper.Export.Configuration;
using AssetRipper.Processing;
using System.Runtime.CompilerServices;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The game the MCP tools work on, and the per-game caches that make repeated queries cheap.
/// </summary>
/// <remarks>
/// The HTTP transport is stateless, so all state lives here. The game is the one <see cref="GameFileLoader"/> holds,
/// whoever loaded it. Every distinct game gets a new load generation, which invalidates IDs held by the caller only in
/// the sense that cursors are rejected; caches are keyed by the game object and disappear with it.
/// </remarks>
internal static class McpGame
{
	private static readonly ConditionalWeakTable<GameData, McpGameCache> Caches = new();
	private static int generationCounter;

	/// <summary>
	/// A game that replaces the loaded one, so tests can work on an in-memory game.
	/// </summary>
	internal static GameData? TestOverride { get; set; }

	/// <summary>
	/// The settings the tools read and change. They are shared with the web interface.
	/// </summary>
	public static FullConfiguration Settings => GameFileLoader.Settings;

	/// <summary>
	/// The loaded game, or null.
	/// </summary>
	public static GameData? Current => TestOverride ?? GameFileLoader.LoadedGameData;

	/// <summary>
	/// The load generation of the current game, or 0 when nothing is loaded.
	/// </summary>
	public static int Generation => Current is { } gameData ? GetCache(gameData).Generation : 0;

	/// <summary>
	/// The cache of the loaded game.
	/// </summary>
	/// <exception cref="McpToolException">No game is loaded.</exception>
	public static McpGameCache Require()
	{
		GameData gameData = Current ?? throw McpToolException.NotLoaded();
		return GetCache(gameData);
	}

	/// <summary>
	/// The cache of <paramref name="gameData"/>, created on first use with a new load generation.
	/// </summary>
	public static McpGameCache GetCache(GameData gameData)
	{
		return Caches.GetValue(gameData, static data => new McpGameCache(data, Interlocked.Increment(ref generationCounter)));
	}
}
