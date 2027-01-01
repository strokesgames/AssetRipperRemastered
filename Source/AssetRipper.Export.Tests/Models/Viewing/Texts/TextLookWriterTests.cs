using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Buffers;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The part of a material that only texts have, as the page reads it.
/// </summary>
internal class TextLookWriterTests
{
	/// <summary>
	/// The page takes the property as the sign of a text, so nothing else can have it.
	/// </summary>
	[Test]
	public async Task OnlyTheMaterialOfATextHasThePart()
	{
		await Assert.That(Write(null)).IsEqualTo("{}");
	}

	[Test]
	public async Task WhatIsSwitchedOffIsNotThere()
	{
		TextLook look = new() { Size = new Vector2(1024, 512), Slope = 0.25f, Weight = 0.5f, BoldWeight = 0.75f, OutlineColor = Vector4.One };

		await Assert.That(Write(look)).IsEqualTo("""{"text":{"picture":"distance","size":[1024,512],"slope":0.25,"weights":[0.5,0.75],"softness":0}}""");
	}

	[Test]
	public async Task LineAndShadowHaveTheirColors()
	{
		TextLook look = new()
		{
			Picture = TextPicture.Distance,
			Slope = 0.25f,
			Softness = 0.125f,
			OutlineWidth = 0.5f,
			OutlineColor = new Vector4(4, 2, 0, 0.5f),
			Shadow = new TextShadow(new Vector4(0, 0, 0, 1), new Vector2(0.25f, -0.25f), 0.125f, 0.0625f, true),
		};

		await Assert.That(Write(look)).IsEqualTo("""{"text":{"picture":"distance","size":[1,1],"slope":0.25,"weights":[0,0],"softness":0.125,"outline":{"color":[1,0.5,0,0.5],"width":0.5},"shadow":{"color":[0,0,0,1],"offset":[0.25,-0.25],"weight":0.125,"softness":0.0625,"inner":true}}}""");
	}

	/// <summary>
	/// JSON has no NaN, and a damaged material must not end the whole description.
	/// </summary>
	[Test]
	public async Task BrokenNumbersBecomeZero()
	{
		TextLook look = new() { Picture = TextPicture.Cover, Slope = float.NaN, Weight = float.NaN };

		await Assert.That(Write(look)).IsEqualTo("""{"text":{"picture":"cover","size":[1,1],"slope":0,"weights":[0,0],"softness":0}}""");
	}

	[Test]
	public async Task EveryReasonHasItsOwnName()
	{
		TextProblem[] problems = Enum.GetValues<TextProblem>().Where(static problem => problem is not TextProblem.None).ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(TextProblems.GetName(TextProblem.None)).IsNull();
			await Assert.That(problems.Select(TextProblems.GetName).Distinct().Count()).IsEqualTo(problems.Length);
		}
	}

	private static string Write(TextLook? look)
	{
		ArrayBufferWriter<byte> output = new();
		using (Utf8JsonWriter json = new(output))
		{
			json.WriteStartObject();
			TextLookWriter.Write(json, look);
			json.WriteEndObject();
		}
		return Encoding.UTF8.GetString(output.WrittenSpan);
	}
}
