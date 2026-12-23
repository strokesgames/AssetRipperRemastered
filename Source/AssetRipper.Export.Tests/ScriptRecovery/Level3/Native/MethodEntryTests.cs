using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The registers and the stack of a method that has just been called.
/// </summary>
internal class MethodEntryTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	private ManagedType Int16 => game.FindField("Unit", "level").Type;

	[Test]
	public async Task NarrowArgumentsAreExtendedWhereTheConventionSaysSo()
	{
		NativeState extended = Enter(true, [InRegister(Int16, Register.RSI), InRegister(game.Boolean, Register.RDX)]);
		NativeState plain = Enter(false, [InRegister(Int16, Register.RSI), InRegister(game.Boolean, Register.RDX)]);
		Term number = terms.Argument(0, Int16);
		Term condition = terms.Argument(1, game.Boolean);

		using (Assert.Multiple())
		{
			await Assert.That(extended.Read(Register.ESI)).IsSameReferenceAs(terms.SignExtend(number, 32));
			await Assert.That(extended.Read(Register.EDX)).IsSameReferenceAs(terms.ZeroExtend(condition, 32));
			await Assert.That(extended.Read(Register.RSI).Contains(TermContents.Undefined)).IsTrue().Because("only 32 bits are defined");
			await Assert.That(plain.Read(Register.SI)).IsSameReferenceAs(number);
			await Assert.That(plain.Read(Register.ESI).Contains(TermContents.Undefined)).IsTrue();
		}
	}

	[Test]
	public async Task ArgumentsCanBeInVectorRegistersAndOnTheStack()
	{
		NativeState state = Enter(false,
		[
			InRegister(game.Single, Register.XMM2),
			new ArgumentPlacement(game.Int64, [new PlacedPiece(NativeLocation.OnStack(0x10), 0, 8)], false),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(terms.Truncate(state.Read(Register.XMM2), 32)).IsSameReferenceAs(terms.Argument(0, game.Single));
			await Assert.That(state.Frame.Load(terms, 0x10, 8)).IsSameReferenceAs(terms.Argument(1, game.Int64));
			await Assert.That(() => state.Frame.Store(0x10, terms.Constant(1, 64))).ThrowsNothing().Because("the argument belongs to the method");
			await Assert.That(() => state.Frame.Store(0x18, terms.Constant(1, 64))).Throws<StubException>().Because("nothing behind it does");
		}
	}

	[Test]
	public async Task TheMethodInfoIsOnlyRefusedWhenItIsUsed()
	{
		NativeState state = Enter(false, [InRegister(game.Int32, Register.RCX)]);

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(state.Read(Register.ECX))).IsNull();
			await Assert.That(FindReason(state.Read(Register.R9))).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(FindReason(state.Read(Register.R8))).IsEqualTo(StubReason.UndefinedValue);
		}
	}

	[Test]
	public async Task AStructureIsDividedIntoItsParts()
	{
		NativeState packed = Enter(false, [new ArgumentPlacement(game.Point, [InRegister(Register.RCX, 0, 8)], false)]);
		NativeState divided = Enter(false, [new ArgumentPlacement(game.Point, [InRegister(Register.RSI, 0, 4), InRegister(Register.XMM0, 4, 4)], false)]);
		Term point = terms.Argument(0, game.Point);
		Term x = terms.Member(point, 0, game.Int32);
		Term y = terms.Member(point, 1, game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(packed.Read(Register.ECX)).IsSameReferenceAs(x);
			await Assert.That(terms.Extract(packed.Read(Register.RCX), 32, 32)).IsSameReferenceAs(y);
			await Assert.That(divided.Read(Register.ESI)).IsSameReferenceAs(x);
			await Assert.That(terms.Truncate(divided.Read(Register.XMM0), 32)).IsSameReferenceAs(y);
			await Assert.That(FindReason(divided.Read(Register.RSI))).IsEqualTo(StubReason.UndefinedValue).Because("only four bytes are passed there");
		}
	}

	[Test]
	public async Task ALargeStructureIsACopyThatBelongsToTheMethod()
	{
		NativeState state = Enter(false,
		[
			new ArgumentPlacement(game.Point, [InRegister(Register.RCX, 0, 8)], true),
			new ArgumentPlacement(game.Point, [InRegister(Register.RDX, 0, 8)], true),
		]);
		int first = NativeState.GetStackOffset(state.Read(Register.RCX))!.Value;
		int second = NativeState.GetStackOffset(state.Read(Register.RDX))!.Value;
		Term y = terms.Member(terms.Argument(0, game.Point), 1, game.Int32);
		Term beforeStore = state.Frame.Load(terms, first + 4, 4);
		state.Frame.Store(first, terms.Constant(7, 32));

		using (Assert.Multiple())
		{
			await Assert.That(beforeStore).IsSameReferenceAs(y);
			await Assert.That(state.Frame.Load(terms, first, 8)).IsSameReferenceAs(terms.Concat(y, terms.Constant(7, 32)));
			await Assert.That(state.Frame.Load(terms, second, 4)).IsSameReferenceAs(terms.Member(terms.Argument(1, game.Point), 0, game.Int32));
			await Assert.That(() => state.Frame.Store(first + 8, terms.Constant(7, 32))).Throws<StubException>().Because("the copy ends there");
			await Assert.That(state.Clone().Frame.Load(terms, first, 4)).IsSameReferenceAs(terms.Constant(7, 32));
		}
	}

	[Test]
	public async Task AnUnknownStructureOnlyMattersIfItIsUsed()
	{
		ManagedType overlay = game.FindType("Overlay");
		NativeState state = Enter(false,
		[
			new ArgumentPlacement(overlay, [InRegister(Register.RCX, 0, 8)], true),
			new ArgumentPlacement(overlay, [InRegister(Register.RDX, 0, 4), InRegister(Register.XMM0, 4, 4)], false),
			InRegister(game.Int32, Register.R8),
		]);

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(state.Read(Register.R8D))).IsNull();
			await Assert.That(FindReason(state.Read(Register.RCX))).IsEqualTo(StubReason.UnknownTypeLayout);
			await Assert.That(FindReason(state.Read(Register.EDX))).IsEqualTo(StubReason.UnknownTypeLayout);
			await Assert.That(state.Read(Register.EDX)).IsNotSameReferenceAs(terms.Truncate(state.Read(Register.XMM0), 32));
			await Assert.That(NativeState.GetStackOffset(state.Read(Register.RCX))).IsNull().Because("nobody knows how large the copy is");
		}
	}

	[Test]
	public async Task ALargeReturnValueIsReadFromTheMemoryOfTheCaller()
	{
		FixedConvention convention = new(new MethodPlacement([], NativeLocation.InRegister(Register.R9), [], NativeLocation.InRegister(Register.RCX), false));
		MethodEntry entry = new(game.FindMethod("Unit", "Locate"), convention, new SampleTypeLayout(game.Model), terms);
		NativeState state = entry.CreateState();
		state.Frame.Store(NativeState.GetStackOffset(state.Read(Register.RCX))!.Value, terms.Constant((5ul << 32) | 7, 64));
		StubReason? withoutAddress = FindReason(() => entry.ReadReturnValue(state));
		state.Write(Register.RAX, state.Read(Register.RCX));

		using (Assert.Multiple())
		{
			await Assert.That(withoutAddress).IsEqualTo(StubReason.UndefinedValue).Because("every method returns the address, too");
			await Assert.That(entry.ReadReturnValue(state)).IsSameReferenceAs(terms.Aggregate(game.Point, [terms.Constant(7, 32), terms.Constant(5, 32)]));
		}
	}

	private static StubReason? FindReason(Term value)
	{
		return FindReason(() => ValueRules.CheckExpressible(value));
	}

	private static StubReason? FindReason(Action action)
	{
		try
		{
			action();
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private NativeState Enter(bool isExtended, ImmutableArray<ArgumentPlacement> arguments)
	{
		FixedConvention convention = new(new MethodPlacement(arguments, NativeLocation.InRegister(Register.R9), [], null, isExtended));
		return new MethodEntry(game.FindMethod("Unit", "Enlist"), convention, new SampleTypeLayout(game.Model), terms).CreateState();
	}

	private static ArgumentPlacement InRegister(ManagedType type, Register register)
	{
		return new ArgumentPlacement(type, [InRegister(register, 0, type.Width / 8)], false);
	}

	private static PlacedPiece InRegister(Register register, int offset, int size)
	{
		return new PlacedPiece(NativeLocation.InRegister(register), offset, size);
	}

	/// <summary>
	/// A convention that passes the arguments of every method in the same places.
	/// </summary>
	private sealed class FixedConvention(MethodPlacement placement) : ICallingConvention
	{
		public RegisterFile Registers => RegisterFile.X64;

		public int ShadowSpace => 0;

		public MethodPlacement GetPlacement(ManagedMethod method)
		{
			return placement;
		}

		public bool IsPreserved(NativeRegister register)
		{
			return register == Register.RBX || register == Register.RBP || register == Register.RSP;
		}
	}
}
