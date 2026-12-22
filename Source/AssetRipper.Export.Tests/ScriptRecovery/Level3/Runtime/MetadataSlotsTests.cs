using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Text;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class MetadataSlotsTests
{
	[Test]
	[Arguments("", true)]
	[Arguments("Hello\0", true)]
	[Arguments("\U0001F600", true)]
	[Arguments("\uFFFD", false)]
	public async Task ATextWithAReplacedCharacterIsNotCertain(string text, bool expected)
	{
		await Assert.That(MetadataSlots.IsCertain(text)).IsEqualTo(expected);
	}

	[Test]
	public async Task HalfOfASurrogatePairDoesNotSurviveTheMetadata()
	{
		// This is what the build does to a text, and it cannot be undone.
		string stored = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(new string([(char)0xD800, 'a'])));

		using (Assert.Multiple())
		{
			await Assert.That(stored).IsEqualTo("\uFFFDa");
			await Assert.That(MetadataSlots.IsCertain(stored)).IsFalse();
		}
	}
}
