using AssetRipper.GUI.Web.Paths;

namespace AssetRipper.GUI.Web;

/// <summary>
/// Shows the <see cref="UnityVersionSupport"/> warning at the top of every page while such a game is loaded.
/// </summary>
public static class UnityVersionNotice
{
	/// <summary>
	/// Writes the notice, or nothing when the loaded game is fully supported or no game is loaded.
	/// </summary>
	/// <param name="writer">The page being written.</param>
	public static void Write(TextWriter writer)
	{
		if (UnityVersionSupport.Current is { } warning)
		{
			Write(writer, warning);
		}
	}

	/// <summary>
	/// Writes the notice for <paramref name="warning"/>.
	/// </summary>
	/// <param name="writer">The page being written.</param>
	/// <param name="warning">The warning to show.</param>
	public static void Write(TextWriter writer, UnityVersionWarning warning)
	{
		using (new Div(writer).WithClass("alert alert-warning mt-3 mb-2").WithCustomAttribute("role", "alert").WithId("unity-version-warning").End())
		{
			writer.Write(UnityVersionSupport.GetMessage(warning).ToHtml());
		}
	}
}
