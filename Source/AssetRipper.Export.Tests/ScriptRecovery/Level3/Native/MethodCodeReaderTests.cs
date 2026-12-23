using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Methods with exception handlers must never get as far as the lifter.
/// </summary>
internal class MethodCodeReaderTests
{
	private const ulong ImageBase = SyntheticUnwindInformation.ImageBase;

	/// <summary>
	/// The flags are those that the compilers give to such methods: MSVC marks a <c>finally</c>, a <c>catch</c> and the disposal of
	/// an enumerator with both flags.
	/// </summary>
	[Test]
	[Arguments("a foreach that disposes its enumerator", NativePlatform.Windows, 3)]
	[Arguments("a catch that returns", NativePlatform.Windows, 1)]
	[Arguments("a finally", NativePlatform.Windows, 2)]
	[Arguments("a try with catch and finally", NativePlatform.Windows, 3)]
	[Arguments("a foreach that disposes its enumerator", NativePlatform.SystemV, 1)]
	[Arguments("a catch in a static constructor", NativePlatform.SystemV, 1)]
	public async Task AMethodWithAHandlerIsRefused(string description, NativePlatform platform, int flags)
	{
		MethodCodeReader reader = CreateReader(platform, new(0x1000, 0x1010), new(0x1010, 0x1080, flags));

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(reader, 0x1010)).IsEqualTo(StubReason.ExceptionHandler).Because(description);
			await Assert.That(FindReason(reader, 0x1000)).IsNull();
		}
	}

	[Test]
	public async Task AHandlerInARemotePartCounts()
	{
		MethodCodeReader reader = CreateReader(NativePlatform.Windows, new(0x1000, 0x1010, 1), new(0x1010, 0x1080), new(0x1080, 0x1090, Parent: 0));

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(reader, 0x1000)).IsEqualTo(StubReason.ExceptionHandler);
			await Assert.That(FindReason(reader, 0x1010)).IsNull();
		}
	}

	[Test]
	public async Task AMethodWithoutInformationIsOnlyALeafOnWindows()
	{
		MethodCodeReader windows = CreateReader(NativePlatform.Windows, new(0x1000, 0x1010), new(0x1090, 0x10A0));
		MethodCodeReader systemV = CreateReader(NativePlatform.SystemV, new(0x1000, 0x1010), new(0x1090, 0x10A0));
		MethodCode code = windows.Read(ImageBase + 0x1024);

		using (Assert.Multiple())
		{
			await Assert.That(code.IsExact).IsFalse();
			await Assert.That(code.Ranges.Single()).IsEqualTo(new CodeRange(ImageBase + 0x1024, 0x6C)).Because("the next function starts there");
			await Assert.That(code.Bytes.Single().Length).IsEqualTo(0x6C);
			await Assert.That(FindReason(systemV, 0x1024)).IsEqualTo(StubReason.UnknownUnwindInformation);
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task TheCodeIsExactlyThatOfTheFunction(NativePlatform platform)
	{
		MethodCode code = CreateReader(platform, new(0x1000, 0x1010), new(0x1010, 0x1085)).Read(ImageBase + 0x1010);

		using (Assert.Multiple())
		{
			await Assert.That(code.IsExact).IsTrue();
			await Assert.That(code.Address).IsEqualTo(ImageBase + 0x1010);
			await Assert.That(code.Ranges.Single()).IsEqualTo(new CodeRange(ImageBase + 0x1010, 0x75));
			await Assert.That(code.Bytes.Single().Length).IsEqualTo(0x75);
		}
	}

	[Test]
	public async Task ImpossibleAddressesAreRefused()
	{
		MethodCodeReader reader = CreateReader(NativePlatform.Windows, new(0x1000, 0x1010), new(0x1010, 0x1080), new(0x1FF0, 0x2010));

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(reader, 0x3000)).IsEqualTo(StubReason.NoNativeCode).Because("there is no code");
			await Assert.That(FindReason(reader, 0x5000)).IsEqualTo(StubReason.NoNativeCode).Because("there is data");
			await Assert.That(FindReason(reader, 0x1018)).IsEqualTo(StubReason.UnknownUnwindInformation).Because("it is inside another function");
			await Assert.That(FindReason(reader, 0x1FF0)).IsEqualTo(StubReason.NoNativeCode).Because("the function is longer than the section");
		}
	}

	[Test]
	public async Task ALargeMethodIsRefused()
	{
		EngineLimits limits = new(0x40, 6000, 60000, 400, 2000000, 24, 400, 40);
		SyntheticImage image = SyntheticUnwindInformation.Create(NativePlatform.Windows, new(0x1000, 0x1040), new(0x1040, 0x1081), new(0x10A0, 0x10B0), new(0x10B0, 0x10D8), new(0x10D8, 0x10F1, Parent: 3));
		MethodCodeReader reader = new(image, UnwindTables.Create(image), limits);

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(reader, 0x1000)).IsNull();
			await Assert.That(FindReason(reader, 0x1040)).IsEqualTo(StubReason.CodeSizeLimit);
			await Assert.That(FindReason(reader, 0x10B0)).IsEqualTo(StubReason.CodeSizeLimit).Because("both parts count");
			await Assert.That(reader.Read(ImageBase + 0x1800).Bytes.Single().Length).IsEqualTo(0x40).Because("nothing else ends the leaf function");
		}
	}

	private static MethodCodeReader CreateReader(NativePlatform platform, params ReadOnlySpan<SyntheticFunction> functions)
	{
		SyntheticImage image = SyntheticUnwindInformation.Create(platform, functions);
		return new MethodCodeReader(image, UnwindTables.Create(image), EngineLimits.Default);
	}

	private static StubReason? FindReason(MethodCodeReader reader, ulong offset)
	{
		try
		{
			reader.Read(ImageBase + offset);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}
}
