using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class TermSubstitutionTests
{
	private readonly TermFactory factory = new(EngineLimits.Default);
	private readonly TermSubstitution substitution;
	private readonly Term x;
	private readonly Term y;

	public TermSubstitutionTests()
	{
		substitution = new TermSubstitution(factory);
		x = factory.Unknown(32);
		y = factory.Unknown(32, 1);
	}

	[Test]
	public async Task WhatIsReplacedLaterCountsForTermsThatWereAlreadySeen()
	{
		Term product = factory.Multiply(x, y);
		Term sum = factory.Add(product, factory.Int32(1));
		substitution.Set(x, factory.Int32(2));
		Term first = substitution.Apply(sum);
		substitution.Set(y, factory.Int32(5));
		Term second = substitution.Apply(sum);
		substitution.Set(x, factory.Int32(3));
		Term third = substitution.Apply(sum);
		substitution.Set(product, factory.Int32(7));
		Term fourth = substitution.Apply(sum);

		using (Assert.Multiple())
		{
			await Assert.That(first).IsSameReferenceAs(factory.Add(factory.Scale(y, 2), factory.Int32(1)));
			await Assert.That(second).IsSameReferenceAs(factory.Int32(11));
			await Assert.That(third).IsSameReferenceAs(factory.Int32(16));
			await Assert.That(fourth).IsSameReferenceAs(factory.Int32(8)).Because("the product was looked at before and gave 15");
		}
	}

	[Test]
	public async Task AReplacementIsNotLookedAtAgain()
	{
		substitution.Set(x, y);
		substitution.Set(y, x);

		using (Assert.Multiple())
		{
			await Assert.That(substitution.Apply(x)).IsSameReferenceAs(y);
			await Assert.That(substitution.Apply(factory.Subtract(x, y))).IsSameReferenceAs(factory.Subtract(y, x));
		}
	}

	/// <summary>
	/// A path goes on from what was known on another one, and what it learns must stay its own.
	/// </summary>
	[Test]
	public async Task ACopyLearnsForItself()
	{
		Term sum = factory.Add(x, y);
		substitution.Set(x, factory.Int32(2));
		substitution.Apply(sum);
		TermSubstitution copy = substitution.Clone();
		copy.Set(y, factory.Int32(5));

		using (Assert.Multiple())
		{
			await Assert.That(copy.Apply(sum)).IsSameReferenceAs(factory.Int32(7));
			await Assert.That(substitution.Apply(sum)).IsSameReferenceAs(factory.Add(y, factory.Int32(2)));
		}
	}

	[Test]
	public async Task WithoutReplacementsNothingIsLookedAt()
	{
		Term product = factory.Multiply(x, y);
		int work = factory.Work;

		using (Assert.Multiple())
		{
			await Assert.That(substitution.IsEmpty).IsTrue();
			await Assert.That(substitution.Apply(product)).IsSameReferenceAs(product);
			await Assert.That(factory.Work).IsEqualTo(work);
		}
	}

	/// <summary>
	/// Terms share their parts, so a value like that of a hash function has more occurrences of its parts than anybody can look at.
	/// </summary>
	[Test]
	public async Task SharedPartsAreLookedAtOnce()
	{
		Term sum = x;
		for (int i = 0; i < 100; i++)
		{
			sum = factory.Xor(factory.Multiply(sum, y), factory.ShiftRight(sum, factory.Constant(3, 8)));
		}
		substitution.Set(factory.Unknown(32, 2), x);

		await Assert.That(substitution.Apply(sum)).IsSameReferenceAs(sum);
	}

	[Test]
	public async Task AReplacementOfAnotherWidthIsRefused()
	{
		substitution.Set(x, factory.Constant(1, 8));

		await Assert.That(() => substitution.Apply(factory.Add(x, y))).Throws<ArgumentException>();
	}
}
