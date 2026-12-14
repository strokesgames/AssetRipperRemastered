using AssetRipper.Import.Logging;
using ModelContextProtocol.Protocol;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Creates tool results and runs tool bodies so that every failure becomes an error result with a code.
/// </summary>
internal static class McpResults
{
	/// <summary>
	/// A successful result with one text block.
	/// </summary>
	public static CallToolResult Text(string text)
	{
		CallToolResult result = new();
		// The content block has required members, so it can only be created with an initializer.
		result.Content = [new TextContentBlock { Text = text }];
		return result;
	}

	/// <summary>
	/// An error result: <c>{"error":{"code","message","hint"}}</c> with <see cref="CallToolResult.IsError"/> set.
	/// </summary>
	public static CallToolResult Error(McpErrorCode code, string message, string? hint = null)
	{
		McpResponse response = new(McpResponse.MinMaxBytes * 4);
		response.Json.WriteStartObject();
		response.Json.WriteStartObject("error");
		response.Json.WriteString("code", code.ToString());
		response.Json.WriteString("message", McpText.Truncate(message, 2000));
		if (hint is not null)
		{
			response.Json.WriteString("hint", hint);
		}
		response.Json.WriteEndObject();
		response.Json.WriteEndObject();
		CallToolResult result = response.ToResult();
		result.IsError = true;
		return result;
	}

	/// <summary>
	/// Runs a synchronous tool body and turns its failures into error results.
	/// </summary>
	/// <param name="tool">The tool name, for the log.</param>
	/// <param name="body">Writes the result.</param>
	public static CallToolResult Run(string tool, Func<CallToolResult> body)
	{
		try
		{
			return body();
		}
		catch (McpToolException ex)
		{
			return Error(ex.Code, ex.Message, ex.Hint);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Logger.Error(LogCategory.General, $"MCP tool {tool} failed", ex);
			return Error(McpErrorCode.Failed, $"{ex.GetType().Name}: {ex.Message}");
		}
	}

	/// <summary>
	/// Runs an asynchronous tool body and turns its failures into error results.
	/// </summary>
	/// <param name="tool">The tool name, for the log.</param>
	/// <param name="body">Writes the result.</param>
	public static async Task<CallToolResult> RunAsync(string tool, Func<Task<CallToolResult>> body)
	{
		try
		{
			return await body();
		}
		catch (McpToolException ex)
		{
			return Error(ex.Code, ex.Message, ex.Hint);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Logger.Error(LogCategory.General, $"MCP tool {tool} failed", ex);
			return Error(McpErrorCode.Failed, $"{ex.GetType().Name}: {ex.Message}");
		}
	}
}
