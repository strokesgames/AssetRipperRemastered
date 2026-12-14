namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// The error codes a Remastered MCP tool reports in its <c>{"error":{"code":...}}</c> result.
/// </summary>
internal enum McpErrorCode
{
	/// <summary>
	/// No game is loaded.
	/// </summary>
	NotLoaded,
	/// <summary>
	/// A load or export job is running, so the request was not started.
	/// </summary>
	Busy,
	/// <summary>
	/// The requested asset, job, file or field does not exist.
	/// </summary>
	NotFound,
	/// <summary>
	/// An argument is missing, malformed or out of range.
	/// </summary>
	InvalidArgument,
	/// <summary>
	/// A paging cursor belongs to a game that is no longer loaded.
	/// </summary>
	StaleCursor,
	/// <summary>
	/// The request was understood but refused, for example to protect existing files.
	/// </summary>
	Refused,
	/// <summary>
	/// The operation was attempted and failed.
	/// </summary>
	Failed,
}
