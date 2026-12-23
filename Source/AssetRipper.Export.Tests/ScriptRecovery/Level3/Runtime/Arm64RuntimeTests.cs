using AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What is different about functions of the runtime and generated code on ARM64.
/// </summary>
internal class Arm64RuntimeTests
{
	private const int StackPointer = 31;
	private const int ConstructorFinished = 224;
	private readonly HandmadeImage image = new(NativePlatform.Arm64);

	private NativeFunctionTrace Trace(Action<Arm64Assembler> body, params ulong[] functions)
	{
		ulong address = image.AddArm64Function(99, body);
		CodeRunReader code = new(image);
		NativeTracer tracer = new(code, image, new NoReturnAnalysis(code, image, image, image.Managed.Contains), image.Platform);
		return tracer.Trace(address, functions.Contains);
	}

	private GeneratedCodeCensus TakeCensus()
	{
		return GeneratedCodeCensus.Take(image, image, [.. image.Managed.Order()], a => image.MethodInfos.TryGetValue(a, out NativeRegister register) ? register : null);
	}

	private static Term Entry(NativeFunctionTrace trace, int register)
	{
		return trace.Terms.Runtime(new EntryRegister(NativeRegister.General(register)), 64);
	}

	private static Term ReadFirst(NativeFunctionTrace trace)
	{
		return trace.Terms.Runtime(new LoadedValue(Entry(trace, 0), 8, 0), 64);
	}

	[Test]
	public async Task ArgumentsAreFollowedThroughACall()
	{
		ulong callee = image.AddArm64Function(0, c => c.Ret());
		NativeFunctionTrace trace = Trace(c => c.Enter().Mov(19, 0).Bl(callee).Mov(1, 0).Mov(0, 19).Bl(callee).Leave().Ret(), callee);
		NativePath path = trace.Paths.Single();
		NativeCall[] calls = [.. path.Calls];

		using (Assert.Multiple())
		{
			await Assert.That(path.End).IsEqualTo(NativePathEnd.Returns);
			await Assert.That(calls[1].Arguments[0]).IsEqualTo(Entry(trace, 0));
			await Assert.That(calls[1].Arguments[1]).IsEqualTo(calls[0].Result);
			await Assert.That(calls[1].Arguments[2].Kind).IsEqualTo(TermKind.Undefined);
		}
	}

	[Test]
	public async Task AFunctionReturnsOnlyToItsCaller()
	{
		ulong callee = image.AddArm64Function(0, c => c.Ret());

		await Assert.That(Trace(c => c.Bl(callee).Ret(), callee).Paths.Single().End).IsEqualTo(NativePathEnd.Unknown).Because("the call has changed x30");
	}

	[Test]
	public async Task ACalleeWithAnAddressOnTheStackKeepsTheAddressToReturnTo()
	{
		ulong callee = image.AddArm64Function(0, c => c.Ret());
		// The variable is at sp + 24, and x19 is a value like any other.
		NativeFunctionTrace trace = Trace(c => c.Add(StackPointer, StackPointer, -32).Str(30, StackPointer).Str(1, StackPointer, 16).Add(0, StackPointer, 24).Bl(callee)
			.Ldr(0, StackPointer, 16).Ldr(30, StackPointer).Add(StackPointer, StackPointer, 32).Ret(), callee);

		using (Assert.Multiple())
		{
			await Assert.That(trace.Paths.Single().End).IsEqualTo(NativePathEnd.Returns);
			await Assert.That(trace.Paths.Single().Value!.Kind).IsEqualTo(TermKind.Undefined).Because("the function may have changed what is next to its variable");
		}
	}

	[Test]
	public async Task ANumberThatIsWrittenBackAtOnceIsOnlyRead()
	{
		// ldaxr x8, [x0] and stlxr w9, x8, [x0]
		NativeFunctionTrace read = Trace(c => c.Label("again").Word(0xC85FFC08).Word(0xC809FC08).Cbnz(9, "again", false).Mov(0, 8).Ret());

		using (Assert.Multiple())
		{
			await Assert.That(read.Paths.Single().Events).IsEmpty();
			await Assert.That(read.Paths.Single().Value).IsEqualTo(ReadFirst(read));
		}
	}

	[Test]
	public async Task ANumberThatChangesAtOnceIsWritten()
	{
		// ldaxr x8, [x0], add x8, x8, #1 and stlxr w9, x8, [x0]
		NativeFunctionTrace changed = Trace(c => c.Word(0xC85FFC08).Add(8, 8, 1).Word(0xC809FC08).Mov(0, 8).Ret());

		await Assert.That(changed.Paths.Single().Events.OfType<NativeStore>().Count()).IsEqualTo(1);
	}

	[Test]
	// ldaddal, ldclral, ldeoral and ldsetal with add, bic, eor and orr
	[Arguments(0xF8E00020u, 0x8B100011u, true)]
	[Arguments(0xF8E01020u, 0x8A300011u, true)]
	[Arguments(0xF8E02020u, 0xCA100011u, true)]
	[Arguments(0xF8E03020u, 0xAA100011u, true)]
	// swpal with a loop that does something else
	[Arguments(0xF8E08020u, 0xAA100011u, false)]
	[Arguments(0xF8E00020u, 0xCB100011u, false)]
	public async Task ZeroCombinedWithANumberInMemoryIsAWayToReadIt(uint instruction, uint operation, bool isRead)
	{
		ulong hasInstructions = image.AddData();
		ulong helper = image.AddArm64Function(0, c => c.Word(0xD503245F).Page(16, hasInstructions).Ldrb(16, 16, (int)(hasInstructions & 0xFFF)).Cbz(16, "loop", false).Word(instruction).Ret()
			.Label("loop").Mov(16, 0).Label("again").Word(0xC85FFC20).Word(operation).Word(0xC80FFC31).Cbnz(15, "again", false).Ret());
		// The address is in x0 and the function takes it in x1.
		NativeFunctionTrace trace = Trace(c => c.Enter().Mov(1, 0).Mov(0, 31).Bl(helper).Leave().Ret());

		using (Assert.Multiple())
		{
			await Assert.That(trace.Paths.Single().Events.Length).IsEqualTo(isRead ? 0 : 1);
			await Assert.That(trace.Paths.Single().Value == ReadFirst(trace)).IsEqualTo(isRead);
		}
	}

	[Test]
	public async Task FunctionsOfOtherLibrariesAreCalledThroughAStub()
	{
		ulong pointer = image.AddImport("memcpy");
		ulong stub = image.AddArm64Function(0, c => c.Page(16, pointer).Ldr(17, 16, (int)(pointer & 0xFFF)).Add(16, 16, (int)(pointer & 0xFFF)).Br(17));
		ulong other = image.AddArm64Function(1, c => c.Page(16, pointer).Ldr(17, 16, (int)(pointer & 0xFFF)).Add(15, 16, (int)(pointer & 0xFFF)).Br(17));
		CodeRunReader code = new(image);

		using (Assert.Multiple())
		{
			await Assert.That(code.Read(stub).IsImportStub).IsTrue();
			await Assert.That(image.FindImport(code.Read(stub).Pointer)).IsEqualTo("memcpy");
			await Assert.That(code.Read(other).End).IsEqualTo(CodeRunEnd.ComputedJump);
		}
	}

	[Test]
	public async Task PointersOfTheLoaderAreFollowed()
	{
		ulong target = image.AddData();
		ulong pointer = image.AddPointer(target);
		NativeFunctionTrace trace = Trace(c => c.Page(0, pointer).Ldr(0, 0, (int)(pointer & 0xFFF)).Ret());

		await Assert.That(trace.Paths.Single().Value).IsEqualTo(trace.Terms.Constant(target, 64));
	}

	[Test]
	public async Task TheCensusSeesMetadataThroughTheTableOfTheLoader()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		ulong text = image.AddSlot(MetadataUsageKind.String, 1);
		ulong typePointer = image.AddPointer(type);
		ulong helper = HandmadeImage.GetFunction(50);
		image.AddArm64Function(0, c => c.Enter()
			.Page(19, typePointer).Ldr(19, 19, (int)(typePointer & 0xFFF)).Mov(0, 19).Bl(helper)
			.Ldr(0, 19).Bl(helper)
			.Address(0, text).Ldr(0, 0).Bl(helper)
			.MovImmediate(0, 5).Bl(helper)
			.Bl(helper).Leave().Ret(), true);
		CallTargetUse use = TakeCensus().Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.Calls).IsEqualTo(5);
			await Assert.That(use.SlotAddresses).IsEqualTo(1);
			await Assert.That(use.Classes).IsEqualTo(1);
			await Assert.That(use.OtherMetadata).IsEqualTo(1);
			await Assert.That(use.OtherConstants).IsEqualTo(1);
		}
	}

	[Test]
	public async Task TheCensusSeesClassesStaticFieldsAndBarriers()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		ulong initialize = HandmadeImage.GetFunction(50);
		ulong barrier = HandmadeImage.GetFunction(51);
		image.AddArm64Function(0, c => c.Enter().Mov(19, 1)
			.Page(8, type).Ldr(0, 8, (int)(type & 0xFFF)).LdrW(8, 0, ConstructorFinished).Cbnz(8, "finished", false).Bl(initialize)
			.Label("finished").Page(8, type).Ldr(8, 8, (int)(type & 0xFFF)).Ldr(8, 8, 184).Str(19, 8, 16).Add(0, 8, 16).Bl(barrier).Leave().Ret(), true);
		GeneratedCodeCensus census = TakeCensus();

		using (Assert.Multiple())
		{
			await Assert.That(census.Calls[initialize].SkippedByOffset).IsEquivalentTo(new Dictionary<int, int>() { [ConstructorFinished] = 1 });
			await Assert.That(census.StaticAccesses.Single().Key).IsEqualTo(new StaticAccess(type, 184, 16, 8));
			await Assert.That(census.Calls[barrier].StoredAddresses).IsEqualTo(1);
		}
	}

	[Test]
	public async Task TheCensusSeesVirtualCalls()
	{
		// The class of the object is in x8, the method in x9 and what describes it in x1.
		image.AddArm64Function(0, c => c.Enter().Ldr(8, 0).Ldr(9, 8, 360).Ldr(1, 8, 368).Blr(9).Leave().Ret(), true);
		GeneratedCodeCensus census = TakeCensus();

		using (Assert.Multiple())
		{
			await Assert.That(census.VirtualEntries.Single().Key).IsEqualTo(360);
			await Assert.That(census.VirtualMethodDistances.Single().Key).IsEqualTo(8);
		}
	}

	[Test]
	public async Task TheCensusSeesHowSharedCodeFindsItsTypes()
	{
		ulong prepare = HandmadeImage.GetFunction(50);
		// x1 has the MethodInfo, whose class is at 32 and whose own table is at 56. The table of the class is at 192.
		ulong method = image.AddArm64Function(0, c => c.Enter().Mov(19, 1).Ldr(8, 1, 32).Ldr(8, 8, 192).Ldr(9, 8, 16)
			.Ldr(8, 19, 56).Cbnz(8, "prepared").Mov(0, 19).Bl(prepare)
			.Label("prepared").Ldr(8, 19, 56).Ldr(0, 8, 8).Leave().Ret(), true);
		image.MethodInfos.Add(method, NativeRegister.General(1));
		GeneratedCodeCensus census = TakeCensus();

		using (Assert.Multiple())
		{
			await Assert.That(census.ClassContexts.Single().Key).IsEqualTo(new ClassContextAccess(32, 192));
			await Assert.That(census.MethodContexts.Keys.Order().ToArray()).IsEquivalentTo([32, 56]).Because("a class looks like a table too");
			await Assert.That(census.Calls[prepare].SkippedByPointer).IsEquivalentTo(new Dictionary<int, int>() { [56] = 1 });
			await Assert.That(census.Calls[prepare].SkippedByPointerOfMethod).IsEquivalentTo(new Dictionary<int, int>() { [56] = 1 });
			await Assert.That(census.Calls[prepare].SkippedByOffset).IsEmpty();
		}
	}

	[Test]
	public async Task TheCensusSeesTheTestOfASingleBit()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		ulong initialize = HandmadeImage.GetFunction(50);
		image.AddArm64Function(0, c => c.Enter().Page(8, type).Ldr(0, 8, (int)(type & 0xFFF))
			.Ldrb(8, 0, 0x127).TestBit(8, 1, false, "finished").LdrW(8, 0, ConstructorFinished).Cbnz(8, "finished", false).Bl(initialize)
			.Label("finished").Leave().Ret(), true);
		CallTargetUse use = TakeCensus().Calls[initialize];

		using (Assert.Multiple())
		{
			await Assert.That(use.TestedBits).IsEquivalentTo(new Dictionary<int, int>() { [0x127 * 8 + 1] = 1 });
			await Assert.That(use.SkippedByOffset).IsEquivalentTo(new Dictionary<int, int>() { [ConstructorFinished] = 1 });
		}
	}

	[Test]
	public async Task TheCensusKeepsWhatIsTheSameOnAllWays()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		ulong other = image.AddSlot(MetadataUsageKind.String, 1);
		ulong helper = HandmadeImage.GetFunction(50);
		image.AddArm64Function(0, c => c.Enter().Page(19, type).Ldr(19, 19, (int)(type & 0xFFF)).Mov(0, 19)
			.Cbz(1, "else").MovImmediate(2, 1).B("end").Label("else").MovImmediate(2, 2).Label("end").Bl(helper)
			.Mov(0, 19).Cbz(1, "last").Page(0, other).Ldr(0, 0, (int)(other & 0xFFF)).Label("last").Bl(helper).Leave().Ret(), true);
		CallTargetUse use = TakeCensus().Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.Calls).IsEqualTo(2);
			await Assert.That(use.Classes).IsEqualTo(1).Because("the class is in x0 on both ways to the first call");
			await Assert.That(use.OtherMetadata).IsEqualTo(0).Because("only one way to the second call has the string");
		}
	}

	/// <summary>
	/// A function writes its message to a variable whose address is in x8, and then throws an exception with it.
	/// </summary>
	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task AMessageForAnExceptionIsWrittenThroughX8(bool isMessage)
	{
		ulong global = image.AddData();
		ulong import = image.AddImport("__cxa_throw");
		ulong name = image.AddText("InvalidCastException");
		ulong space = image.AddText("System");
		ulong stub = image.AddArm64Function(1, c => c.Page(16, import).Ldr(17, 16, (int)(import & 0xFFF)).Add(16, 16, (int)(import & 0xFFF)).Br(17));
		ulong raise = image.AddArm64Function(2, c => c.Enter().Bl(stub).Trap());
		ulong export = image.AddArm64Function(3, c => c.Enter().MovImmediate(1, 0).Bl(raise).Trap(), export: "il2cpp_raise_exception");
		ulong create = image.AddArm64Function(4, c => c.Page(0, global).Ldr(0, 0, (int)(global & 0xFFF)).Ret());
		ulong createCast = image.AddArm64Function(5, c => c.Address(2, name).Address(1, space).B(create));
		// The other function changes something of the object, and what is in x8 does not matter to it.
		ulong first = image.AddArm64Function(6, c => _ = isMessage ? c.Str(0, 8).Ret() : c.MovImmediate(8, 1).Str(8, 0, 16).Ret());
		ulong thrower = image.AddArm64Function(7, c => c.Add(StackPointer, StackPointer, -32).Str(30, StackPointer, 16).Add(8, StackPointer, 0).Bl(first)
			.Ldr(0, StackPointer).Bl(createCast).MovImmediate(1, 0).Bl(raise).Trap());
		CodeRunReader code = new(image);
		NoReturnAnalysis returns = new(code, image, image, image.Managed.Contains);
		NativeTracer tracer = new(code, image, returns, image.Platform);
		ExceptionNames exceptions = new(image, image, tracer, returns, new RuntimeFunctions(code, image, tracer, image.Managed.Contains), image.Managed.Contains);

		using (Assert.Multiple())
		{
			await Assert.That(returns.NeverReturns(export)).IsTrue();
			await Assert.That(exceptions.FindThrown(thrower)).IsEqualTo(isMessage ? "InvalidCastException" : null);
		}
	}

	[Test]
	public async Task TheCensusSeesFunctionPointersOfMethods()
	{
		ulong method = image.AddSlot(MetadataUsageKind.Method, 1);
		ulong text = image.AddSlot(MetadataUsageKind.String, 1);
		ulong find = HandmadeImage.GetFunction(50);
		// The constructor of a delegate copies the pointer at 8. The one from a string means nothing.
		image.AddArm64Function(0, c => c.Page(8, method).Ldr(8, 8, (int)(method & 0xFFF)).Ldr(9, 8, 8).Str(9, 0, 24)
			.Page(8, text).Ldr(8, 8, (int)(text & 0xFFF)).Ldr(9, 8, 16).Str(9, 0, 32).Ret(), true);
		// A function of the runtime finds the method that an object has, which is then called with itself in x1.
		image.AddArm64Function(1, c => c.Enter().Mov(19, 0).Page(1, method).Ldr(1, 1, (int)(method & 0xFFF)).Bl(find).Mov(1, 0).Ldr(8, 1, 8).Mov(0, 19).Blr(8).Leave().Ret(), true);
		// Shared code calls a method from its own table.
		ulong shared = image.AddArm64Function(2, c => c.Enter().Ldr(8, 1, 56).Ldr(1, 8, 16).Ldr(8, 1).Blr(8).Leave().Ret(), true);
		image.MethodInfos.Add(shared, NativeRegister.General(1));
		GeneratedCodeCensus census = TakeCensus();

		using (Assert.Multiple())
		{
			await Assert.That(census.VirtualMethodPointers).IsEquivalentTo(new Dictionary<int, int>() { [8] = 2 });
			await Assert.That(census.MethodPointers).IsEquivalentTo(new Dictionary<int, int>() { [0] = 1 });
		}
	}
}
