using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class LinearSumTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);

	/// <summary>
	/// Compilers invert a Boolean by subtracting it from one or by comparing it with zero.
	/// </summary>
	[Test]
	public async Task OneMinusAConditionIsItsOpposite()
	{
		Term condition = factory.Unknown(1);
		Term x = factory.Unknown(32);
		Term opposite = factory.ZeroExtend(factory.Not(condition), 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Subtract(factory.Int32(1), factory.ZeroExtend(condition, 32))).IsSameReferenceAs(opposite);
			await Assert.That(factory.Xor(factory.ZeroExtend(condition, 32), factory.Int32(1))).IsSameReferenceAs(opposite);
			await Assert.That(factory.IfThenElse(condition, factory.Int32(0), factory.Int32(1))).IsSameReferenceAs(opposite);
			await Assert.That(factory.Add(x, opposite)).IsSameReferenceAs(factory.Subtract(factory.Add(x, factory.Int32(1)), factory.ZeroExtend(condition, 32)));
			await Assert.That(factory.Subtract(factory.Int32(1), opposite)).IsSameReferenceAs(factory.ZeroExtend(condition, 32));
			await Assert.That(factory.Subtract(factory.Int32(2), factory.ZeroExtend(condition, 32)).Kind).IsEqualTo(TermKind.Linear);
		}
	}

	[Test]
	public async Task TheOrderOfAdditionsDoesNotMatter()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		Term first = factory.Add(factory.Add(x, factory.Int32(3)), y);
		Term second = factory.Add(y, factory.Add(factory.Int32(3), x));

		using (Assert.Multiple())
		{
			await Assert.That(first).IsSameReferenceAs(second);
			await Assert.That(first.Kind).IsEqualTo(TermKind.Linear);
			await Assert.That(first.Value).IsEqualTo((UInt128)3);
		}
	}

	[Test]
	public async Task EqualPartsAreCombinedAndOppositePartsCancel()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(x, x)).IsSameReferenceAs(factory.Scale(x, 2));
			await Assert.That(factory.Subtract(factory.Add(x, y), y)).IsSameReferenceAs(x);
			await Assert.That(factory.Subtract(x, x)).IsSameReferenceAs(factory.Int32(0));
			await Assert.That(factory.Subtract(factory.Add(x, factory.Int32(5)), factory.Int32(5))).IsSameReferenceAs(x);
		}
	}

	[Test]
	public async Task ArithmeticWrapsAroundInTheWidthOfTheTerm()
	{
		Term x = factory.Unknown(8);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(factory.Constant(200, 8), factory.Constant(100, 8))).IsSameReferenceAs(factory.Constant(44, 8));
			await Assert.That(factory.Scale(x, 256)).IsSameReferenceAs(factory.Constant(0, 8));
			await Assert.That(factory.Scale(factory.Scale(x, 129), 2)).IsSameReferenceAs(factory.Scale(x, 2)).Because("258 is 2 modulo 256");
		}
	}

	[Test]
	public async Task NegationIsAFactorOfMinusOne()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Negate(factory.Negate(x))).IsSameReferenceAs(x);
			await Assert.That(factory.Add(x, factory.Negate(y))).IsSameReferenceAs(factory.Subtract(x, y));
		}
	}

	[Test]
	public async Task SumsOfSingleBitsAreExclusiveOr()
	{
		Term x = factory.Unknown(1);
		Term y = factory.Unknown(1, 1);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(x, y)).IsSameReferenceAs(factory.Xor(x, y));
			await Assert.That(factory.Subtract(x, y)).IsSameReferenceAs(factory.Xor(x, y));
			await Assert.That(factory.Add(x, factory.True)).IsSameReferenceAs(factory.Not(x));
		}
	}

	[Test]
	public async Task AddingTheHighestBitIsInvertingIt()
	{
		Term x = factory.Unknown(32);
		Term sign = factory.Constant(0x80000000, 32);

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(x, sign)).IsSameReferenceAs(factory.Xor(x, sign));
			await Assert.That(factory.Add(factory.Xor(x, sign), sign)).IsSameReferenceAs(x);
			await Assert.That(factory.Add(factory.Xor(x, sign), factory.Int32(1))).IsSameReferenceAs(factory.Add(x, factory.Constant(0x80000001, 32)));
			await Assert.That(factory.Scale(factory.Xor(x, sign), 2)).IsSameReferenceAs(factory.Scale(x, 2)).Because("the highest bit is shifted out");
		}
	}

	[Test]
	public async Task LongSumsAreSortedAndLoseWhatCancels()
	{
		Term[] parts = [.. Enumerable.Range(0, 9).Select(i => factory.Unknown(32, i))];
		LinearSum sum = new(factory, 32);
		for (int i = parts.Length - 1; i >= 0; i--)
		{
			sum.Add(parts[i], (UInt128)(i + 1));
		}
		sum.Add(factory.Scale(parts[4], 5), UInt128.MaxValue);
		Term result = sum.ToTerm();

		using (Assert.Multiple())
		{
			await Assert.That(result.Arguments.SequenceEqual([.. parts[..4], .. parts[5..]])).IsTrue();
			await Assert.That(result.Factors.SequenceEqual(new UInt128[] { 1, 2, 3, 4, 6, 7, 8, 9 })).IsTrue();
		}
	}

	/// <summary>
	/// Nearly every address is a value and a number, so there is a short way for that. It must give the same as the long one.
	/// </summary>
	[Test]
	[Arguments(8)]
	[Arguments(32)]
	[Arguments(64)]
	public async Task AddingANumberIsAnOrdinarySum(int width)
	{
		Term x = factory.Unknown(width);
		Term condition = factory.Equal(factory.Unknown(8, 7), factory.Constant(3, 8));
		Term highest = factory.Constant(TermFactory.SignBit(width), width);
		Term[] values =
		[
			x, factory.Constant(77, width), highest, factory.Add(factory.Scale(x, 3), factory.Unknown(width, 1)), factory.Scale(x, 5), factory.Xor(x, highest),
			factory.Xor(x, factory.Unknown(width, 2)), factory.ZeroExtend(condition, width), factory.ZeroExtend(factory.Not(condition), width),
			factory.Negate(factory.ZeroExtend(condition, width)), factory.Complement(x), factory.Multiply(x, factory.Unknown(width, 1)),
		];

		using (Assert.Multiple())
		{
			foreach (Term value in values)
			{
				foreach (Term number in values.Where(v => v.IsConstant).Concat([factory.Constant(0, width), factory.Constant(1, width), factory.Constant(TermFactory.Mask(width), width)]))
				{
					LinearSum sum = new(factory, width);
					sum.Add(value, UInt128.One);
					sum.Add(number, UInt128.One);
					Term expected = sum.ToTerm();

					await Assert.That(factory.Add(value, number)).IsSameReferenceAs(expected).Because($"{value} + {number}");
					await Assert.That(factory.Add(number, value)).IsSameReferenceAs(expected).Because($"{number} + {value}");
					await Assert.That(factory.Subtract(value, factory.Negate(number))).IsSameReferenceAs(expected).Because($"{value} - -{number}");
				}
			}
		}
	}
}
