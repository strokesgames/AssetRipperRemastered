using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// What a caller passes, read the way different callees would.
/// </summary>
internal class CallArgumentsTests
{
	private const int CalleeStackPointer = -0x40;
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly NativeState state;
	private readonly CallArguments arguments;

	public CallArgumentsTests()
	{
		state = new NativeState(terms, new StackFrame(0x40));
		LifterServices services = new LifterHarness(NativePlatform.Windows).Services with { Model = game.Model, Types = new SampleTypeLayout(game.Model) };
		arguments = new CallArguments(terms, state, new ManagedMemory(services, terms, new EffectRecorder(terms, 0, [], []), new FrameVariables(terms), []), CalleeStackPointer);
	}

	[Test]
	public async Task ANarrowArgumentIsTheLowerEndOfItsPlace()
	{
		Term value = terms.Unknown(64);
		state.Write(Register.RDX, value);
		state.Frame.Store(CalleeStackPointer + 0x28, value);

		using (Assert.Multiple())
		{
			await Assert.That(Read(new ArgumentPlacement(game.Boolean, [InRegister(Register.RDX, 0, 1)], false))).IsSameReferenceAs(terms.Truncate(value, 8));
			await Assert.That(Read(new ArgumentPlacement(game.Int32, [new PlacedPiece(NativeLocation.OnStack(0x28), 0, 4)], false))).IsSameReferenceAs(terms.Truncate(value, 32));
		}
	}

	[Test]
	public async Task AFloatIsInAVectorRegister()
	{
		Term value = terms.Unknown(128);
		state.Write(Register.XMM1, value);

		await Assert.That(Read(new ArgumentPlacement(game.Single, [InRegister(Register.XMM1, 0, 4)], false))).IsSameReferenceAs(terms.Truncate(value, 32));
	}

	[Test]
	public async Task AnArgumentThatWasNeverSetIsUndefined()
	{
		Term? value = Read(new ArgumentPlacement(game.Int32, [InRegister(Register.R9, 0, 4)], false));

		await Assert.That(value!.Contains(TermContents.Undefined)).IsTrue();
	}

	[Test]
	public async Task ASmallStructureIsPacked()
	{
		Term value = terms.Unknown(64);
		state.Write(Register.RDI, value);

		await Assert.That(Read(new ArgumentPlacement(game.Point, [InRegister(Register.RDI, 0, 8)], false)))
			.IsSameReferenceAs(terms.Aggregate(game.Point, [terms.Truncate(value, 32), terms.Extract(value, 32, 32)]));
	}

	[Test]
	public async Task AStructureCanBeInSeveralPlaces()
	{
		Term x = terms.Unknown(32, 0);
		Term y = terms.Unknown(32, 1);
		state.WriteLow(Register.RSI, x);
		state.WriteLow(Register.XMM0, y);

		await Assert.That(Read(new ArgumentPlacement(game.Point, [InRegister(Register.RSI, 0, 4), InRegister(Register.XMM0, 4, 4)], false)))
			.IsSameReferenceAs(terms.Aggregate(game.Point, [x, y]));
	}

	[Test]
	public async Task ALargeStructureIsACopyOnTheStack()
	{
		Term x = terms.Unknown(32, 0);
		Term y = terms.Unknown(32, 1);
		state.Frame.Store(-0x18, x);
		state.Frame.Store(-0x14, y);
		ArgumentPlacement placement = new(game.Point, [InRegister(Register.RDX, 0, 8)], true);
		state.Write(Register.RDX, terms.Add(terms.StackPointer(), terms.SignedConstant(-0x18, 64)));
		Term? copy = Read(placement);
		state.Write(Register.RDX, terms.Constant(5, 64));
		Term? number = Read(placement);
		state.Write(Register.RDX, terms.Runtime(new RuntimeValue(RuntimeValueKind.StaticFields, game.Unit), 64));

		using (Assert.Multiple())
		{
			await Assert.That(copy).IsSameReferenceAs(terms.Aggregate(game.Point, [x, y]));
			await Assert.That(number).IsNull().Because("a number is not the address of a structure");
			await Assert.That(() => Read(placement)).Throws<StubException>().Because("nothing says what is there");
		}
	}

	[Test]
	public async Task TheMethodInfoComesLast()
	{
		Term handle = terms.MethodHandle(game.FindMethod("Unit", "Tick"));
		state.Write(Register.RDX, handle);

		await Assert.That(arguments.ReadMethodInfo(new SampleCallingConvention(NativePlatform.Windows).GetPlacement(game.FindMethod("Unit", "Tick")))).IsSameReferenceAs(handle);
	}

	private Term? Read(ArgumentPlacement placement)
	{
		ImmutableArray<Term>? result = arguments.Read(new MethodPlacement([placement], NativeLocation.InRegister(Register.R9), [], null, false));
		return result?.Single();
	}

	private static PlacedPiece InRegister(Register register, int offset, int size)
	{
		return new PlacedPiece(NativeLocation.InRegister(register), offset, size);
	}
}
