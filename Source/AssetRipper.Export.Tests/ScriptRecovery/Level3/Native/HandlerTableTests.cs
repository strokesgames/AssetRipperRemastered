using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using static AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.SyntheticHandlerTables;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The tables say where an exception goes. A table that is damaged or says something unknown must never look like one without handlers.
/// </summary>
internal class HandlerTableTests
{
	private const string Wrapper = "22Il2CppExceptionWrapper";

	[Test]
	public async Task ElfCallsLeadToTheirLandingPads()
	{
		FunctionHandlers handlers = ReadElf(CreateElf([(0, 0x10, 0, 0), (0x10, 0x20, 0x80, 1), (0x30, 0x10, 0x90, 0)], [(1, 0)], Wrapper))!;

		using (Assert.Multiple())
		{
			await Assert.That(handlers.Handlers.Select(h => (h.Address, h.Selector))).IsEquivalentTo(new[] { (Function + 0x80, 1u), (Function + 0x90, NativeHandler.Cleanup) });
			await Assert.That(Find(handlers, 0x08)).IsEqualTo("none");
			await Assert.That(Find(handlers, 0x10)).IsEqualTo("80");
			await Assert.That(Find(handlers, 0x2B)).IsEqualTo("80");
			await Assert.That(Find(handlers, 0x2D)).IsEqualTo("unknown").Because("the call is on both sides of a border");
			await Assert.That(Find(handlers, 0x30)).IsEqualTo("90");
			await Assert.That(Find(handlers, 0x50)).IsEqualTo("unknown").Because("an exception there ends the program");
			await Assert.That(handlers.FindStart(Function + 0x80)?.Index).IsEqualTo(0);
			await Assert.That(handlers.FindStart(Function + 0x81)).IsNull();
		}
	}

	/// <summary>
	/// The first action that fits decides. An action with the number 0 only cleans up.
	/// </summary>
	[Test]
	public async Task OnlyTheWrapperIsAKnownType()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindElf([(1, 0)], Wrapper)).IsEqualTo("80");
			await Assert.That(FindElf([(0, 1), (1, 0)], Wrapper)).IsEqualTo("80").Because("it cleans up and then looks at the type");
			await Assert.That(FindElf([(1, 0)], "3Foo")).IsEqualTo("unknown");
			await Assert.That(FindElf([(1, 0)], Wrapper + "2")).IsEqualTo("unknown");
			await Assert.That(FindElf([(1, 0)], null)).IsEqualTo("unknown").Because("a handler for everything is no code of IL2CPP");
			await Assert.That(FindElf([(-1, 0)], Wrapper)).IsEqualTo("unknown").Because("that is a list of allowed types");
		}

		static string FindElf((sbyte, sbyte)[] actions, string? name)
		{
			return Find(ReadElf(CreateElf([(0, 0x20, 0x80, 1)], actions, name))!, 0);
		}
	}

	[Test]
	public async Task DamagedElfTablesAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ReadElf(CreateElf([(0x10, 0x10, 0x80, 1), (0, 0x10, 0, 0)], [(1, 0)], Wrapper))).IsNull().Because("the ranges are not in order");
			await Assert.That(ReadElf(CreateElf([(0, 0x20, 0x80, 1), (0x10, 0x20, 0, 0)], [(1, 0)], Wrapper))).IsNull().Because("the ranges overlap");
			await Assert.That(ReadElf(CreateElf([(0xF0, 0x20, 0x80, 1)], [(1, 0)], Wrapper))).IsNull().Because("the range is longer than the function");
			await Assert.That(ReadElf(CreateElf([(0, 0x20, 0x80, 1)], [(1, 0)], Wrapper, 9))).IsNull().Because("the table ends too early");
			await Assert.That(ReadElf(new SyntheticImage(NativePlatform.SystemV, ImageBase))).IsNull().Because("there is no table");
		}
	}

	[Test]
	public async Task WindowsStatesLeadToTheHandler()
	{
		FunctionHandlers compressed = ReadWindows(CreateCompressed([(0x10, 0), (0x20, -1)]))!;
		FunctionHandlers fixedSize = ReadWindows(CreateFixed([(0, -1), (0x10, 0), (0x30, -1)]))!;

		using (Assert.Multiple())
		{
			foreach (FunctionHandlers handlers in new[] { compressed, fixedSize })
			{
				NativeHandler handler = handlers.Handlers.Single();
				await Assert.That(handler.Address).IsEqualTo(MovedHandler);
				await Assert.That(handler.Frame!.CatchObject).IsEqualTo(0x28);
				await Assert.That(handler.Frame.Continuations.Single()).IsEqualTo(Function + 0x40);
				await Assert.That(handlers.Parts.Single().Bytes.Length).IsEqualTo((int)HandlerLength);
				// The return address decides, so the compiler has to put something behind a call at the end of a state.
				await Assert.That(Find(handlers, 0x00)).IsEqualTo("none");
				await Assert.That(Find(handlers, 0x0B)).IsEqualTo("unknown");
				await Assert.That(Find(handlers, 0x10)).IsEqualTo("handler");
				await Assert.That(Find(handlers, 0x2A)).IsEqualTo("handler");
				await Assert.That(Find(handlers, 0x2B)).IsEqualTo("unknown");
				await Assert.That(Find(handlers, 0x30)).IsEqualTo("none");
				await Assert.That(handlers.FindSeparate(MovedHandler + 4)).IsEqualTo(handler);
				await Assert.That(handlers.FindSeparate(Function + 4)).IsNull();
				await Assert.That(handlers.TryFind(Call(MovedHandler + 8), out NativeHandler? around) && around is null).IsTrue().Because("nothing is around the block");
			}
			await Assert.That(compressed.Handlers[0].Frame!.HasNumbers).IsTrue();
			await Assert.That(fixedSize.Handlers[0].Frame!.HasNumbers).IsFalse();
		}
	}

	/// <summary>
	/// Older compilers give the code of a handler an entry with the tables of the function. Then the map says what is around each call in it.
	/// </summary>
	[Test]
	public async Task AHandlerCanShareTheTablesOfItsFunction()
	{
		const uint InHandler = (uint)(Handler - Function);
		(uint, int)[] map = [(0, -1), (0x10, 0), (0x30, -1), (InHandler + 8, 0), (InHandler + 0x10, -1)];
		FunctionHandlers handlers = ReadWindows(CreateFixed(map, handlerData: Data), handlerHasTables: true)!;

		using (Assert.Multiple())
		{
			await Assert.That(Find(handlers, 0x10)).IsEqualTo("handler");
			await Assert.That(FindMoved(0)).IsEqualTo("none");
			await Assert.That(FindMoved(8)).IsEqualTo("handler").Because("the map says so, although the handler would be outside of its block");
			await Assert.That(FindMoved(0x0A)).IsEqualTo("handler");
			await Assert.That(FindMoved(0x0B)).IsEqualTo("unknown").Because("the call returns to another state");
			await Assert.That(FindMoved(0x10)).IsEqualTo("none");
			await Assert.That(ReadWindows(CreateFixed(map, handlerData: Data + 0x800), handlerHasTables: true)).IsNull().Because("the handler has other tables");
			await Assert.That(ReadWindows(CreateFixed(map), handlerHasTables: true)).IsNull().Because("the handler has none after all");
			await Assert.That(ReadWindows(CreateCompressed([(0x10, 0), (0x20, -1)], handlerData: Data), handlerHasTables: true)).IsNull()
				.Because("the map of the compressed form counts from the start of the function and never gets to a handler");
		}

		string FindMoved(uint offset)
		{
			return Find(handlers, MovedHandler + offset);
		}
	}

	/// <summary>
	/// A compiler also lists a block in which nothing throws. It has no addresses then, which does not mean that the tables are damaged.
	/// </summary>
	[Test]
	public async Task AWindowsBlockCanBeWithoutAddresses()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(ReadWindows(CreateCompressed([]))!, 0x10)).IsEqualTo("none");
			await Assert.That(Find(ReadWindows(CreateFixed([]))!, 0x10)).IsEqualTo("none");
		}
	}

	[Test]
	public async Task UnknownWindowsTablesAreRefused()
	{
		(byte, sbyte)[] map = [(0x10, 0), (0x20, -1)];

		using (Assert.Multiple())
		{
			await Assert.That(ReadWindows(CreateCompressed(map, typeName: null))).IsNull().Because("it catches everything");
			await Assert.That(ReadWindows(CreateCompressed(map, typeName: ".?AVexception@std@@"))).IsNull();
			await Assert.That(ReadWindows(CreateCompressed([(0x10, 2)]))).IsNull().Because("there is no such state");
			await Assert.That(ReadWindows(CreateCompressed(map, 0x40), false)).IsNull().Because("nobody knows where the handler ends");
			await Assert.That(ReadWindows(CreateFixed([(0x30, 0), (0x10, -1)]))).IsNull().Because("the addresses are not in order");
			await Assert.That(ReadWindows(CreateFixed([(0, 0)], blockCount: 20000))).IsNull();
			await Assert.That(ReadWindows(CreateFixed([(0, 0)], blockCount: 200))).IsNull().Because("the other blocks are not there");
			await Assert.That(ReadWindows(new SyntheticImage(NativePlatform.Windows, ImageBase))).IsNull();
			// Leaving the state would run a destructor.
			await Assert.That(Find(ReadWindows(CreateCompressed(map, hasDestructor: true))!, 0x10)).IsEqualTo("handler").Because("the block catches the exception itself");
		}
	}

	private static FunctionHandlers? ReadElf(SyntheticImage image)
	{
		return new ElfHandlerTable(image).Read(GetEntry(NativePlatform.SystemV));
	}

	private static FunctionHandlers? ReadWindows(SyntheticImage image, bool knowsHandler = true, bool handlerHasTables = false)
	{
		return new WindowsHandlerTable(image, new HandlerUnwindTable(knowsHandler, handlerHasTables)).Read(GetEntry(NativePlatform.Windows));
	}

	/// <summary>
	/// Where an exception goes from a call of 5 bytes.
	/// </summary>
	private static string Find(FunctionHandlers handlers, uint offset)
	{
		return Find(handlers, Function + offset);
	}

	private static string Find(FunctionHandlers handlers, ulong address)
	{
		return !handlers.TryFind(Call(address), out NativeHandler? handler) ? "unknown"
			: handler is null ? "none"
			: handler.Frame is not null ? "handler"
			: $"{handler.Address - Function:x}";
	}

	private static NativeInstruction Call(ulong address)
	{
		byte[] bytes = [0xE8, 0, 0, 0, 0];
		return InstructionReader.Create(NativeProcessor.X64, [.. bytes], address).Read(address)!;
	}

	/// <summary>
	/// Knows only the handler.
	/// </summary>
	private sealed class HandlerUnwindTable(bool knowsHandler, bool hasTables) : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = knowsHandler && address == Handler ? new UnwindEntry([new CodeRange(Handler, HandlerLength)], hasTables, HandlerInformation) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}
}
