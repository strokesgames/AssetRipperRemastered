namespace AssetRipper.GUI.Web;

/// <summary>
/// Writes the AssetRipperRemastered version into the page footer.
/// </summary>
/// <remarks>
/// The web interface shows no version otherwise, so this is where people find which build they are running.
/// The full version with the whole commit hash is in the tooltip.
/// </remarks>
internal static class RemasteredFooter
{
	/// <summary>
	/// Writes a separator and the version.
	/// </summary>
	public static void Write(TextWriter writer)
	{
		RemasteredVersion version = RemasteredVersion.Current;
		writer.Write(" - ");
		new Span(writer).WithClass("remastered-version").WithCustomAttribute("title", version.InformationalVersion).Close(version.DisplayText);
	}
}
