namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// An expected tool failure that is reported to the client as an error result with a code and a hint.
/// </summary>
internal sealed class McpToolException : Exception
{
	/// <summary>
	/// Creates the exception.
	/// </summary>
	/// <param name="code">The error code.</param>
	/// <param name="message">What went wrong, in one sentence.</param>
	/// <param name="hint">What the caller can do about it, or null.</param>
	public McpToolException(McpErrorCode code, string message, string? hint = null) : base(message)
	{
		Code = code;
		Hint = hint;
	}

	/// <summary>
	/// The error code.
	/// </summary>
	public McpErrorCode Code { get; }

	/// <summary>
	/// What the caller can do about the failure, or null.
	/// </summary>
	public string? Hint { get; }

	/// <summary>
	/// The exception for a request that needs a loaded game.
	/// </summary>
	public static McpToolException NotLoaded()
	{
		return new McpToolException(McpErrorCode.NotLoaded, "No game is loaded.", "Call game_load first.");
	}

	/// <summary>
	/// The exception for an invalid argument.
	/// </summary>
	public static McpToolException Invalid(string message, string? hint = null)
	{
		return new McpToolException(McpErrorCode.InvalidArgument, message, hint);
	}
}
