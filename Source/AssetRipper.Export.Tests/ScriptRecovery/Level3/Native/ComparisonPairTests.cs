using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// The two jumps behind a comparison of floating-point numbers are one question, but only if they lead to the same two places.
/// </summary>
internal class ComparisonPairTests
{
	private const int SpeedOffset = 0x18;
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	[Test]
	public async Task BothJumpsToTheSamePlaceAreAnInequality()
	{
		LiftedMethod method = Lift((c, end) =>
		{
			c.jp(end);
			c.jne(end);
		});

		await Expect(method, true);
	}

	[Test]
	public async Task TheOrderOfTheJumpsDoesNotMatter()
	{
		LiftedMethod method = Lift((c, end) =>
		{
			c.jne(end);
			c.jp(end);
		});

		await Expect(method, true);
	}

	/// <summary>
	/// <c>if (a != b) { .. }</c>: the first jump leads to the instructions behind the second one.
	/// </summary>
	[Test]
	public async Task AJumpOverTheSecondOneIsAnEquation()
	{
		LiftedMethod method = Lift((c, end) =>
		{
			Label isDifferent = c.CreateLabel();
			c.jp(isDifferent);
			c.je(end);
			c.Label(ref isDifferent);
		});

		await Expect(method, false);
	}

	[Test]
	public async Task AJumpThatSkipsTheSecondOneForNumbersIsTheSame()
	{
		LiftedMethod method = Lift((c, end) =>
		{
			Label isDifferent = c.CreateLabel();
			c.jne(isDifferent);
			c.jnp(end);
			c.Label(ref isDifferent);
		});

		await Expect(method, false);
	}

	/// <summary>
	/// "Equal or not a number" is no equation, and neither is "equal" on its own.
	/// </summary>
	[Test]
	public async Task OtherPairsStayApart()
	{
		LiftedMethod either = Lift((c, end) =>
		{
			c.jp(end);
			c.je(end);
		});
		LiftedMethod single = Lift((c, end) => c.jne(end));

		using (Assert.Multiple())
		{
			await Assert.That(either.Blocks).HasCount(4);
			await Assert.That(either.Blocks.Any(b => FindKind(b) is TermKind.FloatEqual)).IsFalse();
			await Assert.That(single.Blocks).HasCount(3);
			await Assert.That(FindKind(single.Blocks[0])).IsEqualTo(TermKind.FloatEqualOrUnordered);
		}
	}

	[Test]
	public async Task JumpsToThreePlacesStayApart()
	{
		LiftedMethod method = harness.Lift("Unit", "SetHealth", c =>
		{
			Label first = c.CreateLabel();
			Label second = c.CreateLabel();
			Compare(c);
			c.jp(first);
			c.jne(second);
			c.mov(__dword_ptr[rcx + 0x10], 1);
			c.ret();
			c.Label(ref first);
			c.mov(__dword_ptr[rcx + 0x10], 2);
			c.ret();
			c.Label(ref second);
			c.mov(__dword_ptr[rcx + 0x10], 3);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(method.Blocks).HasCount(5);
			await Assert.That(FindKind(method.Blocks[0])).IsEqualTo(TermKind.FloatUnordered);
		}
	}

	/// <summary>
	/// Something that is computed between the jumps is only there on one of the ways.
	/// </summary>
	[Test]
	public async Task JumpsWithAnInstructionBetweenThemStayApart()
	{
		LiftedMethod method = Lift((c, end) =>
		{
			c.jp(end);
			c.mov(edx, 5);
			c.jne(end);
		});

		using (Assert.Multiple())
		{
			await Assert.That(method.Blocks).HasCount(4);
			await Assert.That(FindKind(method.Blocks[0])).IsEqualTo(TermKind.FloatUnordered);
		}
	}

	/// <summary>
	/// Two comparisons of different numbers have nothing to do with each other.
	/// </summary>
	[Test]
	public async Task ASecondComparisonIsNoPart()
	{
		LiftedMethod method = harness.Lift("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			Compare(c);
			c.jp(end);
			c.ucomiss(xmm1, xmm1);
			c.jne(end);
			c.mov(__dword_ptr[rcx + 0x10], 1);
			c.Label(ref end);
			c.ret();
		});

		await Assert.That(method.Blocks.Any(b => FindKind(b) is TermKind.FloatEqual)).IsFalse();
	}

	/// <summary>
	/// Lifts a comparison with some jumps, behind which a field is written with a constant and then, at the end, with the argument.
	/// </summary>
	private LiftedMethod Lift(Action<Assembler, Label> jump)
	{
		return harness.Lift("Unit", "SetHealth", c =>
		{
			Label end = c.CreateLabel();
			Compare(c);
			jump(c, end);
			c.mov(__dword_ptr[rcx + 0x10], 1);
			c.ret();
			c.Label(ref end);
			c.mov(__dword_ptr[rcx + 0x10], edx);
			c.ret();
		});
	}

	/// <summary>
	/// Compares a field with the argument.
	/// </summary>
	private static void Compare(Assembler c)
	{
		c.movss(xmm0, __dword_ptr[rcx + SpeedOffset]);
		c.cvtsi2ss(xmm1, edx);
		c.ucomiss(xmm0, xmm1);
	}

	/// <summary>
	/// Expects a single branch that asks whether the numbers are equal.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="isConstantIfEqual">Whether equal numbers lead to the store of the constant, and all others to that of the argument.</param>
	private static async Task Expect(LiftedMethod method, bool isConstantIfEqual)
	{
		BlockExit exit = method.Blocks[0].Exit;
		bool isNegated = exit.Value!.Kind is TermKind.Not;
		LiftedBlock ifEqual = method.Blocks[exit.Edges[isNegated ? 1 : 0].Target];
		LiftedBlock otherwise = method.Blocks[exit.Edges[isNegated ? 0 : 1].Target];

		using (Assert.Multiple())
		{
			await Assert.That(method.Blocks).HasCount(3);
			await Assert.That(FindKind(method.Blocks[0])).IsEqualTo(TermKind.FloatEqual);
			await Assert.That(ifEqual.Effects[0].Arguments[1].IsConstant).IsEqualTo(isConstantIfEqual);
			await Assert.That(otherwise.Effects[0].Arguments[1].IsConstant).IsEqualTo(!isConstantIfEqual);
		}
	}

	/// <summary>
	/// The kind of the condition of a branch without a negation around it, or null if the block does not end with one.
	/// </summary>
	private static TermKind? FindKind(LiftedBlock block)
	{
		return block.Exit is { Kind: BlockExitKind.Branch, Value: { } value } ? value.Kind is TermKind.Not ? value.Arguments[0].Kind : value.Kind : null;
	}
}
