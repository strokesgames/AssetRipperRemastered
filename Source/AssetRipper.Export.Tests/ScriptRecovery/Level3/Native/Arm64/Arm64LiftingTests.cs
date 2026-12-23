using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Methods in ARM64 code, in the shapes that Clang gives them.
/// </summary>
internal class Arm64LiftingTests
{
	private const int StackPointer = 31;
	private const int ConstructorFinished = 224;
	private const ulong Pointers = 0x180012000;
	private readonly LifterHarness harness = new(NativePlatform.Arm64);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private SampleBinary Binary => harness.Binary;

	[Test]
	public async Task AFieldIsAnOffsetFromAnObject()
	{
		LiftedMethod get = Lift("GetHealth", c => c.LdrW(0, 0, 16).Ret());
		LiftedMethod set = Lift("SetHealth", c => c.StrW(1, 0, 16).Ret());

		using (Assert.Multiple())
		{
			await Assert.That(get.Blocks.Single().Exit.Value!.ToString()).Contains("Unit::health");
			await Assert.That(set.Blocks.Single().Effects.Single().Kind).IsEqualTo(EffectKind.Store);
			await Assert.That(set.Blocks.Single().Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Int32));
		}
	}

	[Test]
	public async Task TheAddressToReturnToMustBeRestored()
	{
		ManagedMethod method = harness.AddStaticMethod("Tick", null);
		Binary.AddMethod(method);
		ulong tick = Binary.GetAddress(method)!.Value;

		using (Assert.Multiple())
		{
			await Assert.That(FindReason("SetHealth", c => c.Enter().Bl(tick).Leave().Ret())).IsNull();
			await Assert.That(FindReason("SetHealth", c => c.Bl(tick).Ret())).IsEqualTo(StubReason.UndefinedValue).Because("the call has changed x30");
			await Assert.That(FindReason("SetHealth", c => c.Enter().Bl(tick).Leave().B(tick))).IsNull();
			await Assert.That(FindReason("SetHealth", c => c.Enter().Bl(tick).Ldr(19, StackPointer, 8).Add(StackPointer, StackPointer, 16).B(tick))).IsEqualTo(StubReason.UndefinedValue).Because("it jumps to another method");
		}
	}

	[Test]
	public async Task RegistersOfTheCallerMustBeRestored()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason("SetHealth", c => c.Mov(19, 1).Ret())).IsEqualTo(StubReason.UndefinedValue);
			await Assert.That(FindReason("SetHealth", c => c.Add(StackPointer, StackPointer, -16).Ret())).IsEqualTo(StubReason.UndefinedValue);
			// fmov s8, s0
			await Assert.That(FindReason("SetHealth", c => c.Word(0x1E204008).Ret())).IsEqualTo(StubReason.UndefinedValue);
			// str d8, [sp, #-16]!, fmov s8, s0, ldr d8, [sp], #16
			await Assert.That(FindReason("SetHealth", c => c.Word(0xFC1F0FE8).Word(0x1E204008).Word(0xFC4107E8).Ret())).IsNull().Because("only the lower half belongs to the caller");
		}
	}

	[Test]
	public async Task AMetadataGuardTestsASingleBit()
	{
		LiftedMethod lifted = Lift("Describe", c => WriteGuard(c).Page(8, Binary.GetSlot("unit")).Ldr(0, 8, Low(Binary.GetSlot("unit"))).Leave().Ret());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Single().Effects).IsEmpty();
			await Assert.That(lifted.Blocks.Single().Exit.Value).IsSameReferenceAs(Terms.StringLiteral("unit"));
			await Assert.That(FindReason("Describe", c => WriteGuard(c, value: 2).Page(8, Binary.GetSlot("unit")).Ldr(0, 8, Low(Binary.GetSlot("unit"))).Leave().Ret()))
				.IsEqualTo(StubReason.ControlFlow).Because("the bit that is tested stays clear");
			await Assert.That(FindReason("Describe", c => WriteGuard(c, bit: 1).Page(8, Binary.GetSlot("unit")).Ldr(0, 8, Low(Binary.GetSlot("unit"))).Leave().Ret())).IsNotNull().Because("a boolean has only one bit");
		}
	}

	[Test]
	public async Task SlotsAreReachedThroughATableOfTheLoader()
	{
		harness.Services = harness.Services with { Image = new PointerImage(Binary, Pointers, Binary.GetSlot("unit")) };
		LiftedMethod lifted = Lift("Describe", c => c.Enter()
			.Page(19, Pointers).Ldr(19, 19, Low(Pointers))
			.Page(8, Binary.GuardFlag).Ldrb(8, 8, Low(Binary.GuardFlag)).TestBit(8, 0, true, "loaded")
			.Mov(0, 19).Bl(Binary.GetHelper(HelperRole.InitializeMetadata))
			.MovImmediate(8, 1).Page(9, Binary.GuardFlag).Strb(8, 9, Low(Binary.GuardFlag))
			.Label("loaded").Ldr(0, 19).Leave().Ret());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Single().Exit.Value).IsSameReferenceAs(Terms.StringLiteral("unit"));
			await Assert.That(FindReason("Describe", c => c.Page(19, Pointers + 8).Ldr(19, 19, Low(Pointers + 8)).Ldr(0, 19).Ret())).IsNotNull().Because("nothing is known about the place next to it");
		}
	}

	[Test]
	public async Task AClassIsInitializedOnce()
	{
		ManagedMethod register = harness.AddStaticMethod("Register", null, Game.Unit);
		Binary.AddMethod(register);
		LiftedMethod lifted = harness.LiftArm64(harness.AddStaticMethod("Prepare", null, Game.Unit), c => c.Word(0xA9BE4FFE).Str(0, StackPointer, 16)
			.Page(8, Binary.GuardFlag).Ldrb(8, 8, Low(Binary.GuardFlag)).TestBit(8, 0, true, "loaded")
			.Address(0, Binary.GetSlot(Game.Registry)).Bl(Binary.GetHelper(HelperRole.InitializeMetadata))
			.MovImmediate(8, 1).Page(9, Binary.GuardFlag).Strb(8, 9, Low(Binary.GuardFlag))
			.Label("loaded").Page(8, Binary.GetSlot(Game.Registry)).Ldr(0, 8, Low(Binary.GetSlot(Game.Registry)))
			.LdrW(8, 0, ConstructorFinished).Cbnz(8, "finished", false).Bl(Binary.GetHelper(HelperRole.InitializeClass))
			.Label("finished").Ldr(0, StackPointer, 16).Word(0xA8C24FFE).B(Binary.GetAddress(register)!.Value));

		await Assert.That(lifted.Blocks.Single().Effects.Select(e => e.Kind).ToArray()).IsEquivalentTo([EffectKind.ClassInitialization, EffectKind.Call]);
	}

	[Test]
	public async Task AFailedCheckThrows()
	{
		LiftedMethod lifted = Lift("Attack", c => c.Enter().Cbz(1, "null").StrW(StackPointer, 1, 16).Leave().Ret().Label("null").Bl(Binary.GetHelper(HelperRole.ThrowNullReference)));

		await Assert.That(lifted.Blocks.Single().Effects.Select(e => e.Kind).ToArray()).IsEquivalentTo([EffectKind.NullCheck, EffectKind.Store]);
	}

	[Test]
	public async Task ABranchOfTheMethodHasTwoWays()
	{
		LiftedMethod lifted = Lift("SetHealth", c => c.Word(0x7100003F).BIf(13, "end").StrW(1, 0, 16).Label("end").Ret());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Kind).IsEqualTo(BlockExitKind.Branch).Because("cmp w1, #0 and b.le");
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.Not(Terms.Less(true, Terms.Constant(0, 32), Terms.Argument(1, Game.Int32))));
		}
	}

	[Test]
	public async Task ADivisorThatCanBeZeroIsNotTrusted()
	{
		ManagedMethod divide = harness.AddStaticMethod("Divide", Game.Int32, Game.Int32, Game.Int32);

		using (Assert.Multiple())
		{
			// sdiv w0, w0, w1
			await Assert.That(harness.FindArm64Reason(divide, c => c.Word(0x1AC10C00).Ret())).IsEqualTo(StubReason.UnprovenDivision).Because("ARM64 gives zero, C# throws");
			// mov w8, #7 and sdiv w0, w0, w8
			await Assert.That(harness.FindArm64Reason(divide, c => c.MovImmediate(8, 7).Word(0x1AC80C00).Ret())).IsNull();
		}
	}

	[Test]
	public async Task ALargeResultGoesToTheAddressInX8()
	{
		ManagedMethod locate = harness.AddStaticMethod("Place", Game.FindType("Spot"), Game.Unit);
		LiftedMethod lifted = harness.LiftArm64(locate, c => c.Word(0xA9007D1F).Str(0, 8, 16).Ret());

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks.Single().Exit.Value!.Kind).IsEqualTo(TermKind.Aggregate).Because("nothing has to be in x0");
			await Assert.That(lifted.Blocks.Single().Exit.Value!.Arguments[^1]).IsSameReferenceAs(Terms.Argument(0, Game.Unit));
			await Assert.That(harness.FindArm64Reason(locate, c => c.Str(0, 8, 16).Ret())).IsEqualTo(StubReason.UndefinedValue).Because("a part is missing");
		}
	}

	[Test]
	public async Task TheStackIsAligned()
	{
		LiftedMethod lifted = Lift("Attack", c => c.Add(StackPointer, StackPointer, -16)
			// orr x8, sp, #8 has no encoding, so the address is in another register first
			.Add(9, StackPointer, 0).Word(0xB27D0128).Str(1, 8).Ldr(1, StackPointer, 8).Str(1, 0, 40).Add(StackPointer, StackPointer, 16).Ret());

		await Assert.That(lifted.Blocks.Single().Effects.Single().Arguments[1]).IsSameReferenceAs(Terms.Argument(1, Game.Unit));
	}

	[Test]
	public async Task AtomicInstructionsAreRefused()
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason("Attack", c => c.Word(0x885FFC08).Ret())).IsEqualTo(StubReason.UnsupportedInstruction).Because("ldaxr w8, [x0]");
			await Assert.That(FindReason("Attack", c => c.Word(0x88DFFC08).Ret())).IsEqualTo(StubReason.UnsupportedInstruction).Because("ldar w8, [x0]");
			await Assert.That(FindReason("Attack", c => c.Word(0x00000000))).IsEqualTo(StubReason.ControlFlow).Because("udf");
		}
	}

	private Arm64Assembler WriteGuard(Arm64Assembler assembler, int value = 1, int bit = 0)
	{
		return assembler.Enter()
			.Page(19, Binary.GuardFlag).Ldrb(8, 19, Low(Binary.GuardFlag)).TestBit(8, bit, true, "loaded")
			.Address(0, Binary.GetSlot("unit")).Bl(Binary.GetHelper(HelperRole.InitializeMetadata))
			.MovImmediate(8, value).Strb(8, 19, Low(Binary.GuardFlag))
			.Label("loaded");
	}

	private static int Low(ulong address)
	{
		return (int)(address & 0xFFF);
	}

	private LiftedMethod Lift(string method, Action<Arm64Assembler> assemble)
	{
		return harness.LiftArm64(Game.FindMethod("Unit", method), assemble);
	}

	private StubReason? FindReason(string method, Action<Arm64Assembler> assemble)
	{
		return harness.FindArm64Reason(Game.FindMethod("Unit", method), assemble);
	}

	/// <summary>
	/// An image with one pointer that the loader has written.
	/// </summary>
	private sealed class PointerImage(INativeImage image, ulong pointer, ulong content) : INativeImage
	{
		public NativePlatform Platform => image.Platform;

		public ulong BaseAddress => image.BaseAddress;

		public CodeRange? UnwindTable => image.UnwindTable;

		public bool TryRead(ulong address, Span<byte> destination)
		{
			return image.TryRead(address, destination);
		}

		public bool IsExecutable(ulong address)
		{
			return image.IsExecutable(address);
		}

		public bool IsReadOnly(ulong address, int length)
		{
			return image.IsReadOnly(address, length);
		}

		public bool TryReadPointer(ulong address, out ulong target)
		{
			target = address == pointer ? content : 0;
			return address == pointer;
		}
	}
}
