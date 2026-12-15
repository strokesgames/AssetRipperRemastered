using AssetRipper.GUI.Web.MCP.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using System.Text.Json;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Registers the AssetRipper Remastered MCP tools next to upstream's build tools.
/// </summary>
/// <remarks>
/// The tools are added only when the application was started with <c>--mcp-tools</c>, so by default the <c>/mcp</c>
/// endpoint offers only upstream's tools and <c>get_remastered_version</c>.
/// </remarks>
internal static class RemasteredMcpTools
{
	/// <summary>
	/// The instructions sent to clients when they connect, describing the workflow and the conventions of the tools.
	/// </summary>
	public const string Instructions =
		"AssetRipper Remastered: load, inspect and export Unity games. "
		+ "Workflow: server_info; game_load (android_check first for APK+OBB); game_summary; asset_search, scene_hierarchy, "
		+ "gameobject_components, asset_get, asset_refs, script_list; settings_update; export_start, then job_wait until it ends; "
		+ "export_report, recovery_report, shader_report, log_summary. "
		+ "Loads and exports are jobs: calls return within waitSeconds (max 110) and job_wait polls. "
		+ "IDs: assets a:<bundle>:<collection>:<pathId>, collections c:.., scenes s:..; they change when another game loads. "
		+ "Results are compact JSON capped by maxBytes (default 8192, max 32768); follow nextCursor or offsets. "
		+ "Markers: {\"$more\":N} = items left out, {\"$bytes\":N} = byte array, \"{…}\" = depth limit. Errors carry error.code and a hint.";

	/// <summary>
	/// Whether the Remastered tools are registered. Set from the <c>--mcp-tools</c> argument.
	/// </summary>
	public static bool Enabled { get; set; }

	/// <summary>
	/// Adds the Remastered tools, the server instructions and the log collector when <see cref="Enabled"/>
	/// is set; otherwise changes nothing.
	/// </summary>
	public static IMcpServerBuilder AddRemasteredMcpTools(this IMcpServerBuilder builder)
	{
		if (!Enabled)
		{
			return builder;
		}
		McpLogCollector.Shared.Register();
		builder.Services.Configure<McpServerOptions>(static options => options.ServerInstructions ??= Instructions);
		return builder.WithRemasteredTools();
	}

	/// <summary>
	/// Adds every Remastered tool type with the source-generated JSON options.
	/// </summary>
	internal static IMcpServerBuilder WithRemasteredTools(this IMcpServerBuilder builder)
	{
		JsonSerializerOptions options = McpJsonContext.ToolOptions;
		return builder
			.WithTools<ServerTools>(options)
			.WithTools<GameTools>(options)
			.WithTools<CollectionTools>(options)
			.WithTools<AssetTools>(options)
			.WithTools<AssetSaveTools>(options)
			.WithTools<SceneTools>(options)
			.WithTools<ScriptTools>(options)
			.WithTools<ExportTools>(options)
			.WithTools<JobTools>(options)
			.WithTools<RecoveryTools>(options)
			.WithTools<ShaderTools>(options)
			.WithTools<LogTools>(options)
			.WithTools<SettingsTools>(options);
	}

	/// <summary>
	/// The Remastered tool types, for tests that check every tool.
	/// </summary>
	internal static IReadOnlyList<Type> ToolTypes { get; } =
	[
		typeof(ServerTools),
		typeof(GameTools),
		typeof(CollectionTools),
		typeof(AssetTools),
		typeof(AssetSaveTools),
		typeof(SceneTools),
		typeof(ScriptTools),
		typeof(ExportTools),
		typeof(JobTools),
		typeof(RecoveryTools),
		typeof(ShaderTools),
		typeof(LogTools),
		typeof(SettingsTools),
	];
}
