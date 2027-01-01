namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// A request of the scene viewer that cannot be answered, with a sentence for the person in front of the browser.
/// </summary>
/// <param name="statusCode">The status of the answer.</param>
/// <param name="message">The body of the answer.</param>
internal sealed class ViewerRequestException(int statusCode, string message) : Exception(message)
{
	/// <summary>
	/// The status of the answer.
	/// </summary>
	public int StatusCode { get; } = statusCode;
}
