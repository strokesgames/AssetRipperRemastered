using System.Numerics;
using System.Text.Json;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// Writes the part of a material in the header of a scene that only texts have.
/// </summary>
internal static class TextLookWriter
{
	/// <summary>
	/// Writes the property <c>text</c>, or nothing for the material of something else.
	/// </summary>
	public static void Write(Utf8JsonWriter json, TextLook? look)
	{
		if (look is null)
		{
			return;
		}
		json.WriteStartObject("text"u8);
		json.WriteString("picture"u8, look.Picture switch
		{
			TextPicture.Distance => "distance",
			TextPicture.Cover => "cover",
			_ => "color",
		});
		WriteFloats(json, "size"u8, look.Size.X, look.Size.Y);
		WriteFloat(json, "slope"u8, look.Slope);
		WriteFloats(json, "weights"u8, look.Weight, look.BoldWeight);
		WriteFloat(json, "softness"u8, look.Softness);
		if (look.OutlineWidth > 0)
		{
			json.WriteStartObject("outline"u8);
			WriteColor(json, look.OutlineColor);
			WriteFloat(json, "width"u8, look.OutlineWidth);
			json.WriteEndObject();
		}
		if (look.Shadow is { } shadow)
		{
			json.WriteStartObject("shadow"u8);
			WriteColor(json, shadow.Color);
			WriteFloats(json, "offset"u8, shadow.Offset.X, shadow.Offset.Y);
			WriteFloat(json, "weight"u8, shadow.Weight);
			WriteFloat(json, "softness"u8, shadow.Softness);
			json.WriteBoolean("inner"u8, shadow.IsInner);
			json.WriteEndObject();
		}
		json.WriteEndObject();
	}

	private static void WriteColor(Utf8JsonWriter json, Vector4 color)
	{
		Vector3 limited = SceneHeaderWriter.LimitColor(new Vector3(color.X, color.Y, color.Z));
		WriteFloats(json, "color"u8, limited.X, limited.Y, limited.Z, color.W);
	}

	private static void WriteFloat(Utf8JsonWriter json, ReadOnlySpan<byte> name, float value)
	{
		json.WriteNumber(name, ViewerFormat.Finite(value));
	}

	private static void WriteFloats(Utf8JsonWriter json, ReadOnlySpan<byte> name, params ReadOnlySpan<float> values)
	{
		json.WriteStartArray(name);
		foreach (float value in values)
		{
			json.WriteNumberValue(ViewerFormat.Finite(value));
		}
		json.WriteEndArray();
	}
}
