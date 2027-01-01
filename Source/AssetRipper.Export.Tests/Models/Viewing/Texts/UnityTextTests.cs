using AssetRipper.Export.Modules.Models.Viewing.Texts;
using System.Globalization;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The places of letters against the ones that Unity gave them.
/// </summary>
internal class UnityTextTests
{
	/// <summary>
	/// The numbers have four digits, and the texts are up to five units large.
	/// </summary>
	private const float Tolerance = 0.0011f;

	public static IEnumerable<UnityTextNumbers.Sample> GetSamples()
	{
		return UnityTextNumbers.Samples;
	}

	[Test]
	[MethodDataSource(nameof(GetSamples))]
	public async Task LettersAreWhereUnityPutsThem(UnityTextNumbers.Sample sample)
	{
		TextLayoutResult result = TextLayout.Create(sample.Options, UnityTextNumbers.CreateFont(), new TextFontLibrary(null));

		string[] wrong = sample.Places.Split(' ').Select(place => Check(result, place)).OfType<string>().ToArray();

		using (Assert.Multiple())
		{
			await Assert.That(result.Problem).IsEqualTo(TextProblem.None);
			await Assert.That(result.Letters.Count).IsEqualTo(sample.Count);
			await Assert.That(wrong).IsEmpty();
		}
	}

	private static string? Check(TextLayoutResult result, string place)
	{
		string[] numbers = place.Split(':', ',');
		int index = int.Parse(numbers[0], CultureInfo.InvariantCulture);
		Vector2 expected = new(float.Parse(numbers[1], CultureInfo.InvariantCulture), float.Parse(numbers[2], CultureInfo.InvariantCulture));
		TextLetter letter = result.Letters.LastOrDefault(letter => letter.Index == index);
		Vector3 middle = (letter.BottomLeft + letter.TopRight) / 2;
		return Vector2.Distance(expected, new Vector2(middle.X, middle.Y)) <= Tolerance ? null : FormattableString.Invariant($"{place} is {middle.X:0.0000},{middle.Y:0.0000}");
	}
}
