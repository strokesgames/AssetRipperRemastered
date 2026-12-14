using System.Text;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.UpdateCheck;

/// <summary>
/// Builds release lists shaped like the GitHub REST API response, including fields the update check ignores.
/// </summary>
internal static class ReleaseListJson
{
	public const string RepositoryUrl = "https://github.com/strokesgames/AssetRipperRemastered";

	/// <summary>
	/// A release in the list.
	/// </summary>
	/// <param name="Tag">The tag name.</param>
	/// <param name="Draft">Whether it is a draft.</param>
	/// <param name="Prerelease">Whether it is a pre-release.</param>
	/// <param name="PublishedAt">The publication date, which the check must not use for ordering.</param>
	public readonly record struct Entry(string Tag, bool Draft = false, bool Prerelease = false, string PublishedAt = "2026-12-01T00:00:00Z");

	public static string PageOf(string tag)
	{
		return $"{RepositoryUrl}/releases/tag/{tag}";
	}

	public static string Of(params Entry[] entries)
	{
		using MemoryStream stream = new();
		using (Utf8JsonWriter writer = new(stream))
		{
			writer.WriteStartArray();
			int id = 1000;
			foreach (Entry entry in entries)
			{
				writer.WriteStartObject();
				writer.WriteString("url", $"https://api.github.com/repos/strokesgames/AssetRipperRemastered/releases/{id}");
				writer.WriteString("html_url", PageOf(entry.Tag));
				writer.WriteNumber("id", id);
				writer.WriteStartObject("author");
				writer.WriteString("login", "example");
				writer.WriteNumber("id", 1);
				writer.WriteEndObject();
				writer.WriteString("tag_name", entry.Tag);
				writer.WriteString("target_commitish", "main");
				writer.WriteString("name", $"AssetRipperRemastered {entry.Tag}");
				writer.WriteBoolean("draft", entry.Draft);
				writer.WriteBoolean("prerelease", entry.Prerelease);
				writer.WriteString("created_at", entry.PublishedAt);
				writer.WriteString("published_at", entry.PublishedAt);
				writer.WriteStartArray("assets");
				writer.WriteStartObject();
				writer.WriteString("name", "AssetRipperRemastered_win_x64.zip");
				writer.WriteNumber("size", 47626970);
				writer.WriteEndObject();
				writer.WriteEndArray();
				writer.WriteString("body", "Release notes with \"quotes\" and a [link](https://example.com).");
				writer.WriteEndObject();
				id++;
			}
			writer.WriteEndArray();
		}
		return Encoding.UTF8.GetString(stream.ToArray());
	}
}
