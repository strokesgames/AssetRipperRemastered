using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class ShiftRuleTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task AShiftToTheLeftIsAMultiplication()
	{
		Term x = factory.Unknown(32);

		await Assert.That(factory.ShiftLeft(x, factory.Constant(3, 8))).IsSameReferenceAs(factory.Scale(x, 8));
	}

	[Test]
	[Arguments(8, 8)]
	[Arguments(8, 20)]
	[Arguments(16, 16)]
	[Arguments(16, 31)]
	[Arguments(32, 32)]
	[Arguments(64, 200)]
	public async Task ACountOfTheWidthOrMoreClearsTheValue(int width, int count)
	{
		// An x86 shift masks the count by 31 or 63 even for narrow operands, so "shl al, 20" gives 0 and not "al << 4".
		Term x = factory.Unknown(width);
		Term zero = factory.Constant(0, width);
		Term shift = factory.Constant((UInt128)count, 8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ShiftLeft(x, shift)).IsSameReferenceAs(zero);
			await Assert.That(factory.ShiftRight(x, shift)).IsSameReferenceAs(zero);
			await Assert.That(factory.ShiftRightSigned(x, shift)).IsSameReferenceAs(factory.SignExtend(factory.Extract(x, width - 1, 1), width));
		}
	}

	[Test]
	public async Task AShiftToTheRightIsASlice()
	{
		Term x = factory.Unknown(32);
		Term count = factory.Constant(24, 8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ShiftRight(x, count)).IsSameReferenceAs(factory.ZeroExtend(factory.Extract(x, 24, 8), 32));
			await Assert.That(factory.ShiftRightSigned(x, count)).IsSameReferenceAs(factory.SignExtend(factory.Extract(x, 24, 8), 32));
			await Assert.That(factory.ShiftRight(x, factory.Constant(0, 8))).IsSameReferenceAs(x);
		}
	}

	[Test]
	public async Task ShiftingLeftAndBackCutsOffTheUpperBits()
	{
		// Compilers sign-extend a byte like this.
		Term x = factory.Unknown(32);
		Term count = factory.Constant(24, 8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ShiftRightSigned(factory.ShiftLeft(x, count), count)).IsSameReferenceAs(factory.SignExtend(factory.Truncate(x, 8), 32));
			await Assert.That(factory.ShiftRight(factory.ShiftLeft(x, count), count)).IsSameReferenceAs(factory.And(x, factory.Int32(0xFF)));
		}
	}

	[Test]
	public async Task TheWidthOfTheCountDoesNotMatter()
	{
		// Machine code masks the count in cl, and IL masks it in a 32-bit slot.
		Term x = factory.Unknown(32);
		Term n = factory.Unknown(32, 1);

		Term native = factory.ShiftLeft(x, factory.And(factory.Truncate(n, 8), factory.Constant(31, 8)));
		Term managed = factory.ShiftLeft(x, factory.And(n, factory.Int32(31)));

		await Assert.That(native).IsSameReferenceAs(managed);
	}

	[Test]
	public async Task AnUnsignedNumberHasNoSignToShiftIn()
	{
		Term x = factory.Unknown(8);
		Term n = factory.Unknown(8, 1);
		Term wide = factory.ZeroExtend(x, 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ShiftRightSigned(wide, n)).IsSameReferenceAs(factory.ShiftRight(wide, n));
			await Assert.That(factory.ShiftRight(wide, n)).IsSameReferenceAs(factory.ZeroExtend(factory.ShiftRight(x, n), 32));
		}
	}

	[Test]
	public async Task ZeroStaysZero()
	{
		Term n = factory.Unknown(8);
		Term zero = factory.Int32(0);

		using (Assert.Multiple())
		{
			await Assert.That(factory.ShiftLeft(zero, n)).IsSameReferenceAs(zero);
			await Assert.That(factory.ShiftRight(zero, n)).IsSameReferenceAs(zero);
			await Assert.That(factory.ShiftRightSigned(zero, n)).IsSameReferenceAs(zero);
		}
	}
}
