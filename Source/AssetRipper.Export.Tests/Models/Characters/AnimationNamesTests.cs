using AssetRipper.Export.Modules.Models.Characters;
using System.Text;

namespace AssetRipper.Export.Tests.Models.Characters;

/// <summary>
/// The names of the animations in a file.
/// </summary>
internal class AnimationNamesTests
{
	[Test]
	public async Task OneAnimatedObjectUsesTheNamesOfItsClips()
	{
		AnimationNames names = new(false);

		using (Assert.Multiple())
		{
			await Assert.That(names.Add("Idle", "Larva")).IsEqualTo("Idle");
			await Assert.That(names.Add("Walk", "Larva")).IsEqualTo("Walk");
			await Assert.That(names.Add("Idle", "Larva")).IsEqualTo("Idle (2)").Because("two clips can share a name");
			await Assert.That(names.Add("", "Larva")).IsEqualTo("Clip").Because("a track needs a name");
		}
	}

	[Test]
	public async Task NamesAreUniquePerObjectAndClip()
	{
		AnimationNames names = new(true);

		string[] result = [names.Add("Idle", "Crewmate"), names.Add("Idle", "Crewmate"), names.Add("Idle (2)", "Crewmate"), names.Add("Idle", "Crewmate"), names.Add("Idle", "Ghost")];

		await Assert.That(string.Join(' ', result)).IsEqualTo("Idle|Crewmate Idle|Crewmate (2) Idle (2)|Crewmate Idle|Crewmate (3) Idle|Ghost");
	}

	[Test]
	public async Task ANumberDoesNotMeetTheNameOfAnotherClip()
	{
		AnimationNames names = new(false);

		string[] result = [names.Add("Idle (2)", ""), names.Add("Idle", ""), names.Add("Idle", "")];

		await Assert.That(string.Join('/', result)).IsEqualTo("Idle (2)/Idle/Idle (3)");
	}

	/// <summary>
	/// Blender cuts names after 63 bytes. If only the ends differ, all animations but one would get a meaningless number.
	/// </summary>
	[Test]
	public async Task NamesSurviveTheLimitOfBlender()
	{
		const string longObject = "Character_With_A_Name_That_Is_Longer_Than_Every_Limit_Of_Blender(Clone)";
		string longClip = new('ü', 40);
		AnimationNames names = new(true);
		List<string> result = [];
		for (int i = 0; i < 12; i++)
		{
			result.Add(names.Add("Run_Forward", longObject));
			result.Add(names.Add("Run_Backward", longObject));
			result.Add(names.Add(longClip, longObject));
			result.Add(names.Add("\U0001F3C3" + longClip, longObject));
		}

		using (Assert.Multiple())
		{
			await Assert.That(result.Max(Encoding.UTF8.GetByteCount)).IsLessThanOrEqualTo(AnimationNames.MaxByteCount);
			await Assert.That(result.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(result.Count);
			await Assert.That(result[0]).StartsWith("Run_Forward|Character");
			await Assert.That(result[44]).StartsWith("Run_Forward|Character").And.EndsWith(" (12)");
			await Assert.That(result.Any(name => name.Contains('\uFFFD'))).IsFalse().Because("no character is cut in the middle");
			await Assert.That(result.All(name => name.EnumerateRunes().Sum(rune => rune.Utf16SequenceLength) == name.Length)).IsTrue();
		}
	}
}
