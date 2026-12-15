using AssetRipper.GUI.Web.MCP;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AssetRipper.GUI.Web.Tests.Mcp;

/// <summary>
/// Hosts the MCP endpoint like <see cref="WebApplicationLauncher"/> does and lists its tools over Streamable HTTP.
/// </summary>
internal partial class McpRegistrationTests
{
	private static readonly string[] UpstreamTools = ["get_version", "is_premium_edition"];

	private static readonly string[] RemasteredTools =
	[
		"server_info", "game_load", "android_check", "game_reset", "game_summary", "collection_list", "failed_files",
		"asset_search", "asset_get", "asset_refs", "asset_save", "scene_hierarchy", "gameobject_components",
		"script_list", "script_get", "guid_lookup", "export_start", "export_control", "export_report",
		"job_status", "job_wait", "recovery_report", "shader_report", "log_summary", "settings_get", "settings_update",
	];

	[Test]
	public async Task WithoutTheFlagOnlyUpstreamToolsAreListed()
	{
		await using WebApplication app = await StartAsync(remastered: false);
		JsonElement tools = await ListToolsAsync(app);

		await Assert.That(string.Join(",", McpResult.Strings(tools, "name").Order(StringComparer.Ordinal))).IsEqualTo(string.Join(",", UpstreamTools.Order(StringComparer.Ordinal)));
	}

	[Test]
	public async Task RemasteredToolsAreListedNextToUpstreamTools()
	{
		await using WebApplication app = await StartAsync(remastered: true);
		JsonElement tools = await ListToolsAsync(app);
		List<string> names = McpResult.Strings(tools, "name");

		using (Assert.Multiple())
		{
			await Assert.That(names.Count).IsEqualTo(UpstreamTools.Length + RemasteredTools.Length);
			foreach (string name in UpstreamTools.Concat(RemasteredTools))
			{
				await Assert.That(names.Contains(name)).IsTrue().Because($"{name} must be listed");
			}
			await Assert.That(names.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(names.Count);
		}
	}

	[Test]
	public async Task ToolDefinitionsAreShortAndAnnotated()
	{
		await using WebApplication app = await StartAsync(remastered: true);
		JsonElement tools = await ListToolsAsync(app);

		using (Assert.Multiple())
		{
			await Assert.That(tools.GetRawText().Length < 24 * 1024).IsTrue().Because("every client reads tools/list before its first call");
			foreach (JsonElement tool in tools.EnumerateArray().Where(t => RemasteredTools.Contains(t.GetProperty("name").GetString())))
			{
				string name = tool.GetProperty("name").GetString()!;
				await Assert.That(ToolNameRegex().IsMatch(name)).IsTrue().Because($"{name} must be a valid tool name");
				await Assert.That(tool.GetProperty("description").GetString()!.Length <= 300).IsTrue().Because($"{name} needs a short description");
				JsonElement annotations = tool.GetProperty("annotations");
				await Assert.That(annotations.TryGetProperty("readOnlyHint", out _)).IsTrue().Because($"{name} must say whether it changes anything");
				await Assert.That(annotations.GetProperty("openWorldHint").GetBoolean()).IsFalse().Because($"{name} works offline");
				foreach (JsonProperty parameter in tool.GetProperty("inputSchema").GetProperty("properties").EnumerateObject())
				{
					if (parameter.Value.TryGetProperty("description", out JsonElement description))
					{
						await Assert.That(description.GetString()!.Length <= 100).IsTrue().Because($"{name}.{parameter.Name} needs a short description");
					}
				}
			}
		}
	}

	[Test]
	public async Task ReadOnlyToolsAreMarkedReadOnly()
	{
		await using WebApplication app = await StartAsync(remastered: true);
		JsonElement tools = await ListToolsAsync(app);
		Dictionary<string, bool> readOnly = tools.EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

		using (Assert.Multiple())
		{
			foreach (string name in new[] { "asset_search", "asset_get", "scene_hierarchy", "job_wait", "log_summary", "recovery_report", "settings_get" })
			{
				await Assert.That(readOnly[name]).IsTrue().Because(name);
			}
			foreach (string name in new[] { "game_load", "export_start", "export_control", "settings_update", "asset_save", "game_reset" })
			{
				await Assert.That(readOnly[name]).IsFalse().Because(name);
			}
		}
	}

	[Test]
	public async Task ServerInfoCanBeCalledOverHttp()
	{
		await using WebApplication app = await StartAsync(remastered: true);
		JsonElement result = await PostAsync(app, "tools/call", """{"name":"server_info","arguments":{}}""");
		string text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
		JsonElement info = JsonDocument.Parse(text).RootElement;

		using (Assert.Multiple())
		{
			await Assert.That(info.GetProperty("remasteredFeatures").GetArrayLength()).IsEqualTo(7);
			await Assert.That(info.TryGetProperty("version", out _)).IsTrue();
		}
	}

	[Test]
	public async Task EveryToolParameterHasSourceGeneratedMetadata()
	{
		List<string> missing = [];
		int tools = 0;
		foreach (MethodInfo method in GetToolMethods())
		{
			Type type = method.DeclaringType!;
			{
				tools++;
				foreach (ParameterInfo parameter in method.GetParameters())
				{
					Type parameterType = parameter.ParameterType;
					if (parameterType == typeof(CancellationToken) || parameterType == typeof(IProgress<ProgressNotificationValue>))
					{
						continue;
					}
					if (McpJsonContext.Default.GetTypeInfo(parameterType) is null)
					{
						missing.Add($"{type.Name}.{method.Name}({parameter.Name}: {parameterType.Name})");
					}
				}
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(tools).IsEqualTo(RemasteredTools.Length);
			await Assert.That(RemasteredMcpTools.ToolTypes.Count).IsEqualTo(13).Because("every tool type is checked here");
			await Assert.That(string.Join(", ", missing)).IsEqualTo("").Because("Native AOT needs source-generated metadata for every parameter type");
		}
	}

	private static IEnumerable<MethodInfo> GetToolMethods()
	{
		const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static;
		return typeof(MCP.Tools.ServerTools).GetMethods(Flags)
			.Concat(typeof(MCP.Tools.GameTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.CollectionTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.AssetTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.AssetSaveTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.SceneTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.ScriptTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.ExportTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.JobTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.RecoveryTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.ShaderTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.LogTools).GetMethods(Flags))
			.Concat(typeof(MCP.Tools.SettingsTools).GetMethods(Flags))
			.Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null);
	}

	private static async Task<WebApplication> StartAsync(bool remastered)
	{
		WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
		builder.WebHost.UseUrls("http://127.0.0.1:0");
		IMcpServerBuilder mcp = builder.Services.AddMcpServer()
			.WithHttpTransport(options => options.Stateless = true)
			.WithTools<BuildTools>(AppJsonSerializerContext.Default.Options);
		if (remastered)
		{
			mcp.WithRemasteredTools();
		}
		else
		{
			// The flag is off by default, so this must leave upstream's tools alone.
			mcp.AddRemasteredMcpTools();
		}
		WebApplication app = builder.Build();
		app.MapMcp("/mcp");
		await app.StartAsync();
		return app;
	}

	private static async Task<JsonElement> ListToolsAsync(WebApplication app)
	{
		JsonElement result = await PostAsync(app, "tools/list", "{}");
		return result.GetProperty("tools");
	}

	private static async Task<JsonElement> PostAsync(WebApplication app, string method, string parameters)
	{
		string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
		using HttpClient client = new();
		using HttpRequestMessage request = new(HttpMethod.Post, $"{address}/mcp");
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
		request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
		request.Content = new StringContent($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{parameters}}}""", Encoding.UTF8, "application/json");
		using HttpResponseMessage response = await client.SendAsync(request);
		string body = await response.Content.ReadAsStringAsync();
		// A Streamable HTTP response is either plain JSON or server-sent events whose last data line is the response.
		string json = body.TrimStart().StartsWith('{')
			? body
			: body.Split('\n').Where(line => line.StartsWith("data:", StringComparison.Ordinal)).Select(line => line[5..].Trim()).Last();
		return JsonDocument.Parse(json).RootElement.GetProperty("result").Clone();
	}

	[GeneratedRegex("^[A-Za-z0-9_.-]{1,128}$")]
	private static partial Regex ToolNameRegex();
}
