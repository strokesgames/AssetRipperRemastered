using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;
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

	/// <summary>
	/// Unity 2020 asks first whether a class has a static constructor. Clang reads two bytes for that.
	/// </summary>
	[Test]
	public async Task TheFlagOfAClassCanBeReadWithItsNeighbors()
	{
		Binary.HasConstructorBit = (0x133 * 8) + 2;

		using (Assert.Multiple())
		{
			await Assert.That(Lift("Enlist", c => Assemble(c, Game.Registry, 10)).Blocks.Single().Effects.Select(e => e.Kind).ToArray()).IsEquivalentTo([EffectKind.ClassInitialization]);
			await Assert.That(Lift("Enlist", c => Assemble(c, Game.Unit, 10)).Blocks.Single().Effects).IsEmpty().Because("the class has none");
			await Assert.That(FindReason("Enlist", c => Assemble(c, Game.Registry, 9))).IsNotNull().Because("it is another flag");
			await Assert.That(FindReason("Enlist", c => Assemble(c, Game.Registry, 2))).IsNotNull().Because("it is the same bit of the other byte");
			await Assert.That(Lift("Enlist", c => Assemble(c, Game.Registry, 0, true, HelperRole.SetUpClass)).Blocks.Single().Effects).IsEmpty().Because("the class is only prepared");
			await Assert.That(FindReason("Enlist", c => Assemble(c, Game.Registry, 0, true))).IsEqualTo(StubReason.ControlFlow).Because("that would run a static constructor");
		}

		void Assemble(Arm64Assembler c, ManagedType type, int bit, bool isReady = false, HelperRole role = HelperRole.InitializeClass)
		{
			ulong slot = Binary.GetSlot(type);
			c.Enter().Page(8, Binary.GuardFlag).Ldrb(8, 8, Low(Binary.GuardFlag)).TestBit(8, 0, true, "loaded")
				.Address(0, slot).Bl(Binary.GetHelper(HelperRole.InitializeMetadata)).MovImmediate(8, 1).Page(9, Binary.GuardFlag).Strb(8, 9, Low(Binary.GuardFlag))
				// ldrh w8, [x0, #0x132]
				.Label("loaded").Page(8, slot).Ldr(0, 8, Low(slot)).Word(0x79426408).TestBit(8, bit, isReady, "finished");
			if (!isReady)
			{
				c.LdrW(8, 0, ConstructorFinished).Cbnz(8, "finished", false);
			}
			c.Bl(Binary.GetHelper(role)).Label("finished").Leave().Ret();
		}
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

	/// <summary>
	/// IL2CPP adds a choice for infinity to each conversion to an integer.
	/// </summary>
	[Test]
	public async Task AConversionToAnIntegerHasNoChoice()
	{
		ManagedMethod convert = harness.AddStaticMethod("Convert", Game.Int32, Game.Single);
		Term number = Terms.Argument(0, Game.Single);

		using (Assert.Multiple())
		{
			await Assert.That(Lift(0x7F80, 0x8000).Kind).IsEqualTo(TermKind.ConvertFloatToSigned);
			await Assert.That(Lift(0x7F80, 0x8000).Arguments[0]).IsSameReferenceAs(number);
			await Assert.That(Lift(0x7F00, 0x8000).Kind).IsEqualTo(TermKind.IfThenElse).Because("it is another number than infinity");
			await Assert.That(Lift(0x7F80, 0x7FFF).Kind).IsEqualTo(TermKind.IfThenElse).Because("it is another integer than the smallest one");
		}

		Term Lift(uint infinity, uint smallest)
		{
			// mov w8, #infinity << 16 | fmov s1, w8 | fcvtzs w9, s0 | fcmp s0, s1 | mov w8, #smallest << 16 | csel w0, w8, w9, eq
			return harness.LiftArm64(convert, c => c.Word(0x52A00008 | (infinity << 5)).Word(0x1E270101).Word(0x1E380009).Word(0x1E212000)
				.Word(0x52A00008 | (smallest << 5)).Word(0x1A890100).Ret()).Blocks.Single().Exit.Value!;
		}
	}

	[Test]
	public async Task AConversionToANarrowIntegerHasNoChoiceEither()
	{
		ManagedMethod convert = harness.AddStaticMethod("ConvertNarrow", Game.Int32, Game.Single);

		using (Assert.Multiple())
		{
			await Assert.That(Lift(0x1A8903E0).Kind).IsEqualTo(TermKind.SignExtend).Because("csel w0, wzr, w9, eq");
			await Assert.That(Lift(0x1A890100).Kind).IsEqualTo(TermKind.IfThenElse).Because("csel w0, w8, w9, eq takes 0x7F800000");
			await Assert.That(Lift(0x1A8903E0, 0x11001129).Kind).IsEqualTo(TermKind.IfThenElse).Because("w9 is the integer and 4, w8 is still zero");
			await Assert.That(Lift(0x1A890100, 0x11001129, 0x320107E8).Kind).IsEqualTo(TermKind.IfThenElse).Because("the constant is not the smallest integer and 4");
			await Assert.That(Lift(0x1A890100, 0x11001129, 0x52800088, 0x72B00008).Kind).IsEqualTo(TermKind.Linear).Because("the constant is the smallest integer and 4");
		}

		// mov w8, #0x7F800000 | fmov s1, w8 | fcvtzs w9, s0 | fcmp s0, s1 | sxth w9, w9 or add w9, w9, #4 | mov w8, #4 | movk w8, #0x8000, lsl #16
		Term Lift(uint choice, uint change = 0x13003D29, params uint[] constant)
		{
			return harness.LiftArm64(convert, c =>
			{
				c.Word(0x52AFF008).Word(0x1E270101).Word(0x1E380009).Word(0x1E212000).Word(change);
				foreach (uint word in constant)
				{
					c.Word(word);
				}
				c.Word(choice).Ret();
			}).Blocks.Single().Exit.Value!;
		}
	}

	[Test]
	public async Task TheSignOfAComplementIsAComparison()
	{
		ManagedMethod isPositive = harness.AddStaticMethod("IsPositive", Game.Boolean, Game.Int32);
		// mvn w8, w0 and lsr w0, w8, #31
		LiftedMethod lifted = harness.LiftArm64(isPositive, c => c.Word(0x2A2003E8).Word(0x531F7D00).Ret());

		await Assert.That(lifted.Blocks.Single().Exit.Value).IsSameReferenceAs(Terms.ZeroExtend(Terms.Not(Terms.Extract(Terms.Argument(0, Game.Int32), 31, 1)), 8));
	}

	[Test]
	public async Task AMovingPointerSearchesForAnInterface()
	{
		TypeDefinition walker = Game.Scripts.AddInterface("IWalker");
		walker.AddMethod("Walk", MethodAttributes.Abstract | MethodAttributes.Virtual | MethodAttributes.NewSlot, Game.Scripts.CorLibTypeFactory.Void);
		Game.Unit.Definition!.Interfaces.Add(new InterfaceImplementation(walker));
		ManagedMethod walk = Game.FindMethod("IWalker", "Walk");
		Binary.AddInterfaceMethod(walk, 2);
		ulong slot = Binary.GetSlot(Game.FindType("IWalker"));
		Effect call = Lift("Enlist", c => Search(c, 16, -8, 0)).Blocks.Single().Effects.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Kind).IsEqualTo(EffectKind.VirtualCall);
			await Assert.That(call.Method).IsEqualTo(walk);
			await Assert.That(call.Arguments.Single()).IsSameReferenceAs(Terms.Argument(0, Game.Unit));
			await Assert.That(FindReason("Enlist", c => Search(c, 8, -8, 0))).IsNotNull().Because("it only moves by half an element");
			await Assert.That(FindReason("Enlist", c => Search(c, 24, -8, 0))).IsNotNull().Because("it moves by one element and a half");
			await Assert.That(FindReason("Enlist", c => Search(c, 16, 0, 0))).IsNotNull().Because("it compares the other part of an element");
			await Assert.That(FindReason("Enlist", c => Search(c, 16, -8, 16))).IsNotNull().Because("it takes the start of the next element");
		}

		void Search(Arm64Assembler c, int step, int element, int start)
		{
			c.Enter().Mov(19, 0).Page(8, Binary.GuardFlag).Ldrb(8, 8, Low(Binary.GuardFlag)).TestBit(8, 0, true, "loaded")
				.Address(0, slot).Bl(Binary.GetHelper(HelperRole.InitializeMetadata)).MovImmediate(8, 1).Page(9, Binary.GuardFlag).Strb(8, 9, Low(Binary.GuardFlag))
				.Label("loaded").Page(1, slot).Ldr(1, 1, Low(slot))
				// ldrh w9, [x8, #0x12e]
				.Ldr(8, 19).Word(0x79425D09).Cbz(9, "missing").Ldr(10, 8, 0xB0).Add(10, 10, 8)
				// ldur x11, [x10, #element] | cmp x11, x1 | subs x9, x9, #1
				.Label("loop").Word(0xF840014B | ((uint)(element & 0x1FF) << 12)).Word(0xEB01017F).BIf(0, "found").Word(0xF1000529).Add(10, 10, step).BIf(1, "loop")
				.Label("missing").Mov(0, 19).MovImmediate(2, 2).Bl(0x180008000).B("call")
				// ldrsw x9, [x10, #start] | add x8, x8, x9, lsl #4
				.Label("found").Word(0xB9800149 | ((uint)start / 4 << 10)).Word(0x8B091108).Add(0, 8, 0x138 + 32)
				// ldp x8, x1, [x0]
				.Label("call").Word(0xA9400408).Mov(0, 19).Blr(8).Leave().Ret();
		}
	}

	/// <summary>
	/// The register with an object that is null also has the result.
	/// </summary>
	[Test]
	public async Task ANullReferenceIsReturnedAsANumber()
	{
		ManagedMethod count = harness.AddStaticMethod("Count", Game.Int32, Game.Unit);
		// ldr x0, [x0, #40] has the target, and w0 gets its health.
		LiftedMethod lifted = harness.LiftArm64(count, c => c.Ldr(0, 0, 40).Cbz(0, "end").LdrW(0, 0, 16).Label("end").Ret());
		LiftedBlock last = lifted.Blocks[^1];
		Term[] results = [.. lifted.Blocks.SelectMany(b => b.Exit.Edges).Where(e => e.Target == last.Index).Select(e => e.Arguments.Single())];

		using (Assert.Multiple())
		{
			await Assert.That(last.Exit.Kind).IsEqualTo(BlockExitKind.Return);
			await Assert.That(results.Count(r => r.IsZero && r.Width == 32)).IsEqualTo(1).Because("the object is null on one way");
			await Assert.That(results.Count(r => r.Kind is TermKind.Load)).IsEqualTo(1);
			await Assert.That(harness.FindArm64Reason(count, c => c.Ldr(0, 0, 40).Cbnz(0, "end").LdrW(0, 0, 16).Label("end").Ret())).IsNotNull().Because("the object is not null");
		}
	}

	/// <summary>
	/// A register gets its value from a condition, and then the method branches on the same condition.
	/// </summary>
	[Test]
	public async Task ABranchSettlesAChoiceWithTheSameCondition()
	{
		ManagedMethod aim = harness.AddStaticMethod("Aim", Game.Unit, Game.Unit, Game.Unit);
		// cmp x1, #0 | csel x8, xzr, x0, eq | cbz x1 | without the branch, the choice stays.
		LiftedMethod lifted = harness.LiftArm64(aim, c => c.CompareWithZero(1).Word(0x9A8003E8).Cbz(1, "null").StrW(StackPointer, 1, 16).Mov(0, 8).Ret().Label("null").Mov(0, 8).Ret());
		LiftedMethod open = harness.LiftArm64(aim, c => c.CompareWithZero(1).Word(0x9A8003E8).Mov(0, 8).Ret());
		Term[] results = [.. lifted.Blocks.Where(b => b.Exit.Kind is BlockExitKind.Return).Select(b => b.Exit.Value!)];

		using (Assert.Multiple())
		{
			await Assert.That(results.Count(r => r.IsZero)).IsEqualTo(1);
			await Assert.That(results.Count(r => r == Terms.Argument(0, Game.Unit))).IsEqualTo(1);
			await Assert.That(open.Blocks.Single().Exit.Value!.Kind).IsEqualTo(TermKind.IfThenElse);
		}
	}

	/// <summary>
	/// <c>if (list[index] == null) { Tick(); } return list[index];</c>, where the address of the element is only calculated once. The array
	/// itself is still in x21.
	/// </summary>
	[Test]
	[Arguments(0, true)]
	[Arguments(8, false)]
	public async Task TheAddressOfAnElementIsKeptAcrossBlocks(int step, bool isKnown)
	{
		ManagedMethod tick = harness.AddStaticMethod("Tick", null);
		Binary.AddMethod(tick);
		ManagedMethod create = harness.AddStaticMethod("Create", Game.Model.GetArrayType(Game.Unit));
		Binary.AddMethod(create);
		ManagedMethod method = harness.AddStaticMethod("Find", Game.Unit, Game.Int32);
		void Assemble(Arm64Assembler c)
		{
			// stp x21, x20, [sp, #-16]!
			c.Word(0xA9BF53F5).Enter().Mov(20, 0).Bl(Binary.GetAddress(create)!.Value).Cbz(0, "null").Mov(21, 0)
				// ldr w8, [x0, #24], cmp w20, w8, b.hs range, add x19, x0, w20, uxtw #3
				.LdrW(8, 0, 24).Word(0x6B08029F).BIf(2, "range").Word(0x8B344C13)
				// ldr x8, [x19, #32]!, cbnz x8, end
				.Word(0xF8420E68).Cbnz(8, "end").Bl(Binary.GetAddress(tick)!.Value);
			if (step != 0)
			{
				c.Add(19, 19, step);
			}
			// ldp x21, x20, [sp], #16
			c.Label("end").Ldr(0, 19).Leave().Word(0xA8C153F5).Ret()
				.Label("null").Bl(Binary.GetHelper(HelperRole.ThrowNullReference)).Label("range").Bl(Binary.GetHelper(HelperRole.ThrowIndexOutOfRange));
		}

		if (isKnown)
		{
			LiftedMethod lifted = harness.LiftArm64(method, Assemble);
			await Assert.That(lifted.Blocks.Single(b => b.Exit.Kind is BlockExitKind.Return).Exit.Value!.Kind).IsEqualTo(TermKind.Load);
		}
		else
		{
			await Assert.That(harness.FindArm64Reason(method, Assemble)).IsNotNull().Because("on one way it is the address of the next element");
		}
	}

	/// <summary>
	/// <c>return new Mask { a = a, b = b, e = c };</c>, where the five bytes go to one register, which has nothing to do with numbers.
	/// </summary>
	[Test]
	public async Task TheFieldsOfASmallStructureStayApart()
	{
		TypeSignature single = Game.Scripts.CorLibTypeFactory.Byte;
		ManagedType mask = Game.Model.GetManagedType(Game.Scripts.AddStructure("Mask", single, single, single, single, single));
		ManagedType number = Game.Model.GetManagedType(single);
		ManagedMethod create = harness.AddStaticMethod("Create", mask, number, number, number);
		// and x0, x0, #0xFF, bfi x0, x1, #8, #8, and bfi x0, x2, #32, #8
		Term value = harness.LiftArm64(create, c => c.Word(0x92401C00).Word(0xB3781C20).Word(0xB3601C40).Ret()).Blocks.Single().Exit.Value!;

		using (Assert.Multiple())
		{
			await Assert.That(value.Kind).IsEqualTo(TermKind.Aggregate);
			await Assert.That(value.Arguments.SequenceEqual([Terms.Argument(0, number), Terms.Argument(1, number), Terms.Constant(0, 8), Terms.Constant(0, 8), Terms.Argument(2, number)])).IsTrue();
		}
	}

	/// <summary>
	/// <c>(a &amp; 0xFFFF) | (b &lt;&lt; 16)</c> and rotations are one instruction each. IL has none for them.
	/// </summary>
	[Test]
	// bfi w0, w1, #16, #16
	[Arguments(0x33103C20u, 0x56781234u)]
	// bfi w0, w1, #4, #8
	[Arguments(0x331C1C20u, 0x77771784u)]
	// bfxil w0, w1, #8, #8
	[Arguments(0x33083C20u, 0x77771256u)]
	// extr w0, w1, w0, #8
	[Arguments(0x13802020u, 0x78777712u)]
	// ror w0, w1, #8
	[Arguments(0x13812020u, 0x78123456u)]
	public async Task BitsAreJoinedLikeInTheSource(uint word, uint expected)
	{
		ManagedMethod join = harness.AddStaticMethod("Join", Game.Int32, Game.Int32, Game.Int32);
		Term value = harness.LiftArm64(join, c => c.Word(word).Ret()).Blocks.Single().Exit.Value!;
		Dictionary<Term, Term> arguments = new()
		{
			[Terms.Argument(0, Game.Int32)] = Terms.Constant(0x77771234, 32),
			[Terms.Argument(1, Game.Int32)] = Terms.Constant(0x12345678, 32),
		};

		using (Assert.Multiple())
		{
			await Assert.That(value.ToString()).DoesNotContain("Concat");
			await Assert.That(Terms.Substitute(value, arguments)).IsSameReferenceAs(Terms.Constant(expected, 32));
		}
	}

	/// <summary>
	/// A call leaves only the lower half of v8, and only one of two ways has a call.
	/// </summary>
	[Test]
	public async Task HalvesOfVectorsSurviveACallOnOneWay()
	{
		NativeState first = new(Terms, new StackFrame(0, 0), RegisterFile.Arm64);
		NativeRegister register = NativeRegister.Vector(8);
		Term value = first.Read(register);
		NativeState second = first.Clone();
		second.ForgetUpperHalf(register);
		NativeState joined = NativeState.TryJoin(first, second, (a, _) => Terms.Undefined(a.Width))!;

		using (Assert.Multiple())
		{
			await Assert.That(Terms.Truncate(joined.Read(register), 64)).IsSameReferenceAs(Terms.Truncate(value, 64));
			await Assert.That(joined.Read(register)).IsNotEqualTo(value);
			await Assert.That(NativeState.TryJoin(first, first.Clone(), (a, b) => a == b ? a : null)!.Read(register)).IsSameReferenceAs(value);
		}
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
