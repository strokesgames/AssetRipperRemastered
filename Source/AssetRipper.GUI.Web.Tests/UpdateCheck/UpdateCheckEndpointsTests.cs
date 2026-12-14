using AssetRipper.GUI.Web.UpdateCheck;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

internal class UpdateCheckEndpointsTests
{
	private static readonly string[] ContractProperties = ["currentVersion", "latestVersion", "message", "releaseUrl", "state", "updateAvailable"];

	[Test]
	public async Task AvailableUpdateIsWrittenWithTheFixedPropertyNames()
	{
		UpdateStatus status = new(UpdateCheckState.UpdateAvailable, true, "2.0.0-remastered.1", "2.0.0-remastered.2", "https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.2", "A newer version");

		(int statusCode, string? cacheControl, string? contentType, JsonElement json) = await Invoke(context => UpdateCheckEndpoints.WriteStatus(context, status));

		using (Assert.Multiple())
		{
			await Assert.That(statusCode).IsEqualTo(StatusCodes.Status200OK);
			await Assert.That(cacheControl).IsEqualTo("no-store, max-age=0");
			await Assert.That(contentType).StartsWith("application/json");
			await Assert.That(string.Join(",", json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal))).IsEqualTo(string.Join(",", ContractProperties));
			await Assert.That(json.GetProperty("state").GetString()).IsEqualTo("UpdateAvailable");
			await Assert.That(json.GetProperty("updateAvailable").GetBoolean()).IsTrue();
			await Assert.That(json.GetProperty("currentVersion").GetString()).IsEqualTo("2.0.0-remastered.1");
			await Assert.That(json.GetProperty("latestVersion").GetString()).IsEqualTo("2.0.0-remastered.2");
			await Assert.That(json.GetProperty("releaseUrl").GetString()).IsEqualTo("https://github.com/strokesgames/AssetRipperRemastered/releases/tag/v2.0.0-remastered.2");
			await Assert.That(json.GetProperty("message").GetString()).IsEqualTo("A newer version");
		}
	}

	[Test]
	[Arguments(UpdateCheckState.Pending)]
	[Arguments(UpdateCheckState.Disabled)]
	public async Task StatusWithoutUpdateHasNullDetails(UpdateCheckState state)
	{
		UpdateStatus status = state is UpdateCheckState.Pending ? UpdateStatus.Pending : UpdateStatus.Disabled;

		(_, _, _, JsonElement json) = await Invoke(context => UpdateCheckEndpoints.WriteStatus(context, status));

		using (Assert.Multiple())
		{
			await Assert.That(json.GetProperty("state").GetString()).IsEqualTo(state.ToString());
			await Assert.That(json.GetProperty("updateAvailable").GetBoolean()).IsFalse();
			await Assert.That(json.GetProperty("currentVersion").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(json.GetProperty("latestVersion").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(json.GetProperty("releaseUrl").ValueKind).IsEqualTo(JsonValueKind.Null);
			await Assert.That(json.GetProperty("message").ValueKind).IsEqualTo(JsonValueKind.Null);
		}
	}

	// This changes the process-wide switch read by UpdateCheckService.Shared. With it set, the shared service never
	// reads the settings or makes a request, so the test stays offline.
	[Test]
	[NotInParallel("UpdateCheckService.Shared")]
	public async Task StatusRouteReportsDisabledWhenTurnedOffOnTheCommandLine()
	{
		bool original = UpdateCheckService.DisabledByCommandLine;
		try
		{
			UpdateCheckService.DisabledByCommandLine = true;

			(int statusCode, _, _, JsonElement json) = await Invoke(UpdateCheckEndpoints.HandleStatus);

			using (Assert.Multiple())
			{
				await Assert.That(statusCode).IsEqualTo(StatusCodes.Status200OK);
				await Assert.That(json.GetProperty("state").GetString()).IsEqualTo(nameof(UpdateCheckState.Disabled));
				await Assert.That(json.GetProperty("updateAvailable").GetBoolean()).IsFalse();
				await Assert.That(UpdateCheckService.Shared.IsEnabled).IsFalse();
				await Assert.That(UpdateCheckService.Shared.Result).IsNull();
			}
		}
		finally
		{
			UpdateCheckService.DisabledByCommandLine = original;
		}
	}

	// Mapping must only register the routes; the shared check may start only once the server is listening.
	[Test]
	[NotInParallel("UpdateCheckService.Shared")]
	public async Task MappingRegistersTheRoutesWithoutStartingTheCheck()
	{
		WebApplication app = WebApplication.CreateSlimBuilder().Build();
		try
		{
			UpdateCheckEndpoints.Map(app);

			RouteEndpoint[] endpoints = ((IEndpointRouteBuilder)app).DataSources
				.SelectMany(source => source.Endpoints)
				.OfType<RouteEndpoint>()
				.ToArray();
			RouteEndpoint status = endpoints.Single(e => e.RoutePattern.RawText == UpdateCheckEndpoints.StatusUrl);
			RouteEndpoint script = endpoints.Single(e => e.RoutePattern.RawText == UpdateCheckEndpoints.ScriptUrl);

			using (Assert.Multiple())
			{
				await Assert.That(string.Join(',', status.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])).IsEqualTo(HttpMethods.Get);
				await Assert.That(string.Join(',', script.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])).IsEqualTo(HttpMethods.Get);
				await Assert.That(ReferenceEquals(UpdateCheckService.Shared.Completion, Task.CompletedTask)).IsTrue()
					.Because("no request may be made before the server has started");
			}
		}
		finally
		{
			await app.DisposeAsync();
		}
	}

	[Test]
	[Arguments(new string[] { "--no-update-check" }, true)]
	[Arguments(new string[] { "--headless" }, false)]
	[Arguments(new string[] { }, false)]
	public async Task CommandLineSwitchIsNamedNoUpdateCheck(string[] args, bool expected)
	{
		// The argument class is internal to the web project, so it is reached through its generated Parse method.
		Type type = typeof(WebApplicationLauncher).Assembly.GetType("AssetRipper.GUI.Web.Arguments", throwOnError: true)!;
		MethodInfo parse = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
			.Single(m => m.Name == "Parse" && m.GetParameters() is [{ ParameterType: Type first }, _] && first == typeof(string[]));
		object? arguments = parse.Invoke(null, [args, null]);
		object? value = type.GetProperty("NoUpdateCheck")?.GetValue(arguments);

		using (Assert.Multiple())
		{
			await Assert.That(arguments).IsNotNull();
			await Assert.That(value).IsEqualTo(expected);
		}
	}

	private static async Task<(int StatusCode, string? CacheControl, string? ContentType, JsonElement Json)> Invoke(Func<HttpContext, Task> handler)
	{
		using ServiceProvider services = new ServiceCollection().AddLogging().BuildServiceProvider();
		DefaultHttpContext context = new();
		context.RequestServices = services;
		using MemoryStream body = new();
		context.Response.Body = body;

		await handler(context);

		using JsonDocument document = JsonDocument.Parse(body.ToArray());
		return (context.Response.StatusCode, context.Response.Headers.CacheControl.ToString(), context.Response.ContentType, document.RootElement.Clone());
	}
}
