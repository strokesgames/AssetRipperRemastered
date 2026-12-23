using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The function behind <see cref="Interlocked.CompareExchange{T}(ref T, T, T)"/> in the forms that several versions of Clang give it.
/// </summary>
internal class Arm64AtomicExchangeTests
{
	private const uint Call = 0;

	private static readonly uint[] Unity2020 =
	[
		0xF81E0FF3, 0xA9017BFD, 0x910043FD, 0xC85FFC13, 0xEB02027F, 0x54000081, 0xC808FC01, 0x35FFFF88, 0x14000002, 0xD5033F5F, 0xD5033BBF, Call,
		0xA9417BFD, 0xAA1303E0, 0xF84207F3, 0xD65F03C0,
	];

	private static readonly uint[] Unity2021 =
	[
		0xA9BF7BF3, 0xC85FFC13, 0xEB02027F, 0x54000081, 0xC808FC01, 0x35FFFF88, 0x14000002, 0xD5033F5F, 0xD5033BBF, Call, 0xAA1303E0, 0xA8C17BF3, 0xD65F03C0,
	];

	private static readonly uint[] Unity2022 =
	[
		0xA9BF4FFE, 0xC85FFC08, 0xEB02011F, 0x540000A1, 0xC809FC01, 0x35FFFF89, 0x52800029, 0x14000003, 0xD5033F5F, 0x2A1F03E9, 0xD5033BBF, 0x7100013F,
		0x9A881053, Call, 0xAA1303E0, 0xA8C14FFE, 0xD65F03C0,
	];

	[Test]
	public async Task EveryFormIsRecognized()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsMatch(Unity2020)).IsTrue();
			await Assert.That(IsMatch(Unity2021)).IsTrue();
			await Assert.That(IsMatch(Unity2022)).IsTrue();
		}
	}

	/// <summary>
	/// A single other word makes another function.
	/// </summary>
	[Test]
	[Arguments(1, 0xC85F7C08u, true, "the barrier behind it is enough for the order")]
	[Arguments(1, 0x885FFC08u, false, "it loads only 32 bits")]
	[Arguments(1, 0xC85FFC28u, false, "it loads from the second argument")]
	[Arguments(2, 0xEB01011Fu, false, "it compares with the new reference")]
	[Arguments(2, 0x6B02011Fu, false, "it compares only 32 bits")]
	[Arguments(3, 0x540000A0u, false, "it leaves if the reference is the expected one")]
	[Arguments(4, 0xC809FC02u, false, "it stores the expected reference")]
	[Arguments(4, 0xC809FC21u, false, "it stores somewhere else")]
	[Arguments(5, 0x35FFFFA9u, false, "it does not load again")]
	[Arguments(5, 0x34FFFF89u, false, "it goes around after it has stored")]
	[Arguments(5, 0x35FFFF88u, false, "it looks at something else")]
	[Arguments(6, 0x52800009u, true, "both references are the same then")]
	[Arguments(9, 0x52800029u, false, "it returns the expected reference if there was another one")]
	[Arguments(10, 0xD503201Fu, false, "there is no barrier")]
	[Arguments(12, 0x9A881033u, false, "it returns the new reference")]
	[Arguments(12, 0x1A881053u, false, "it returns only 32 bits")]
	[Arguments(14, 0xAA0203E0u, false, "the call has changed the register")]
	[Arguments(15, 0x910043FFu, false, "it does not restore x19")]
	[Arguments(16, 0xD65F0100u, false, "it goes somewhere else")]
	public async Task EveryWordMatters(int index, uint word, bool isMatch, string reason)
	{
		uint[] words = [.. Unity2022];
		words[index] = word;

		await Assert.That(IsMatch(words)).IsEqualTo(isMatch).Because(reason);
	}

	[Test]
	public async Task OnlyTheGarbageCollectorMayBeCalled()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsMatch(Unity2022, false)).IsFalse().Because("nobody knows what the function does");
			await Assert.That(IsMatch([.. Unity2021[..10], Call, .. Unity2021[10..]])).IsFalse().Because("the first call has changed x0");
			await Assert.That(IsMatch([.. Unity2021[..9], .. Unity2021[10..]])).IsTrue().Because("older games have no incremental garbage collector");
		}
	}

	private static bool IsMatch(uint[] words, bool isBarrier = true)
	{
		HandmadeImage image = new(NativePlatform.Arm64);
		ulong barrier = image.AddArm64Function(0, c => c.Ret());
		ulong address = image.AddArm64Function(1, c =>
		{
			foreach (uint word in words)
			{
				_ = word == Call ? c.Bl(barrier) : c.Word(word);
			}
		});
		return Arm64AtomicExchange.IsMatch(new CodeRunReader(image), address, a => isBarrier && a == barrier);
	}
}
