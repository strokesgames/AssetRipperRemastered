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
	public async Task StructuresAndTheMethodInfoAreOnlyRefusedWhenTheyAreUsed()
	{
		NativeState state = Enter(false, [new ArgumentPlacement(game.Point, [new PlacedPiece(NativeLocation.InRegister(Register.RCX), 0, 8)], false)]);

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(state.Read(Register.ECX))).IsEqualTo(StubReason.StructValue);
			await Assert.That(FindReason(state.Read(Register.R9))).IsEqualTo(StubReason.NotExpressible);
			await Assert.That(FindReason(state.Read(Register.R8))).IsEqualTo(StubReason.UndefinedValue);
		}
	}

	private static StubReason? FindReason(Term value)
	{
		try
		{
			ValueRules.CheckExpressible(value);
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
		return new MethodEntry(game.FindMethod("Unit", "Enlist"), convention, terms).CreateState();
	}

	private static ArgumentPlacement InRegister(ManagedType type, Register register)
	{
		return new ArgumentPlacement(type, [new PlacedPiece(NativeLocation.InRegister(register), 0, type.Width / 8)], false);
	}

	/// <summary>
	/// A convention that passes the arguments of every method in the same places.
	/// </summary>
	private sealed class FixedConvention(MethodPlacement placement) : ICallingConvention
	{
		public int ShadowSpace => 0;

		public MethodPlacement GetPlacement(ManagedMethod method)
		{
			return placement;
		}

		public bool IsPreserved(Register register)
		{
			return register is Register.RBX or Register.RBP or Register.RSP;
		}
	}
}
