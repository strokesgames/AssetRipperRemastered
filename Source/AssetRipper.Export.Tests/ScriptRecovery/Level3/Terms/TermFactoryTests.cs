using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;

internal class TermFactoryTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory factory = new(EngineLimits.Default);

	[Test]
	public async Task TheSameLeafIsTheSameObject()
	{
		using (Assert.Multiple())
		{
			await Assert.That(factory.Constant(5, 32)).IsSameReferenceAs(factory.Constant(0x1_0000_0005, 32));
			await Assert.That(factory.Constant(5, 32)).IsNotSameReferenceAs(factory.Constant(5, 64));
			await Assert.That(factory.StringLiteral("a")).IsSameReferenceAs(factory.StringLiteral(string.Concat("a", "")));
			await Assert.That(factory.StringLiteral("a")).IsNotSameReferenceAs(factory.StringLiteral("A"));
			await Assert.That(factory.Argument(0, game.Unit)).IsSameReferenceAs(factory.Argument(0, game.Unit));
			await Assert.That(factory.Result(1, 2, game.Int32)).IsNotSameReferenceAs(factory.Result(2, 1, game.Int32));
			await Assert.That(factory.Memory(1, 0)).IsNotSameReferenceAs(factory.Memory(0, 1));
			await Assert.That(factory.TypeHandle(game.Unit)).IsNotSameReferenceAs(factory.TypeToken(game.Unit));
			await Assert.That(factory.Undefined(32)).IsNotSameReferenceAs(factory.Undefined(32)).Because("nothing is known about undefined values, not even that they are equal");
		}
	}

	/// <summary>
	/// A finished method can be used by many threads, so nothing may change it.
	/// </summary>
	[Test]
	public async Task AFinishedMethodGetsNoTerms()
	{
		Term argument = factory.Argument(0, game.Int32);
		Term sum = factory.Add(argument, factory.Constant(5, 32));
		factory.Close();

		using (Assert.Multiple())
		{
			await Assert.That(sum.Arguments[0]).IsSameReferenceAs(argument);
			await Assert.That(() => factory.Constant(5, 32)).Throws<InvalidOperationException>();
			await Assert.That(() => factory.Truncate(sum, 8)).Throws<InvalidOperationException>();
			await Assert.That(() => factory.Clone()).Throws<InvalidOperationException>();
		}
	}

	/// <summary>
	/// A method that was lifted once is used twice, and both go on as if they were alone.
	/// </summary>
	[Test]
	public async Task ACopyGoesOnLikeTheOriginal()
	{
		Term argument = factory.Argument(0, game.Int32);
		Term sum = factory.Add(argument, factory.Constant(5, 32));
		factory.Undefined(8);
		TermFactory copy = factory.Clone();
		int work = factory.Work;
		Term own = factory.Multiply(sum, factory.Argument(1, game.Int32));
		Term others = copy.Multiply(sum, copy.Argument(1, game.Int32));

		using (Assert.Multiple())
		{
			await Assert.That(copy.Add(argument, copy.Constant(5, 32))).IsSameReferenceAs(sum);
			await Assert.That(others).IsNotSameReferenceAs(own);
			await Assert.That(others.Id).IsEqualTo(own.Id).Because("the order of operands follows the numbers");
			await Assert.That(copy.ReserveUndefined()).IsEqualTo(factory.ReserveUndefined());
			await Assert.That(copy.Work).IsGreaterThan(work).Because("the work so far counts for both");
		}
	}

	[Test]
	public async Task BooleansAreASingleBit()
	{
		Term argument = factory.Argument(1, game.Boolean);

		using (Assert.Multiple())
		{
			await Assert.That(argument.Width).IsEqualTo(8);
			await Assert.That(argument.Kind).IsEqualTo(TermKind.ZeroExtend);
			await Assert.That(argument.Arguments[0].Type).IsSameReferenceAs(game.Boolean);
			await Assert.That(factory.Not(factory.IsZero(argument))).IsSameReferenceAs(argument.Arguments[0]);
			await Assert.That(factory.Equal(argument, factory.Constant(1, 8))).IsSameReferenceAs(argument.Arguments[0]);
			await Assert.That(factory.Symbol(1, 0, 8, game.Boolean).Kind).IsEqualTo(TermKind.Symbol).Because("anything can be substituted for a symbol");
		}
	}

	[Test]
	public async Task ALengthIsNeverNegative()
	{
		Term length = factory.ArrayLength(factory.Argument(0, game.Model.GetArrayType(game.Int32)));

		using (Assert.Multiple())
		{
			await Assert.That(length.Width).IsEqualTo(32);
			await Assert.That(factory.Less(true, length, factory.Int32(0))).IsSameReferenceAs(factory.False);
			await Assert.That(factory.SignExtend(length, 64)).IsSameReferenceAs(factory.ZeroExtend(length, 64));
		}
	}

	[Test]
	public async Task ContentsAreKnownFromTheOutside()
	{
		Term undefined = factory.Add(factory.Undefined(32), factory.Unknown(32));
		Term stack = factory.Add(factory.StackPointer(), factory.Constant(8, 64));
		Term runtime = factory.Runtime("vtable", 64);
		Term load = factory.Load(factory.Memory(0, 0), factory.FieldAddress(factory.Argument(0, game.Unit), game.FindField("Unit", "health")), game.Int32);

		using (Assert.Multiple())
		{
			await Assert.That(undefined.Contains(TermContents.Undefined)).IsTrue();
			await Assert.That(factory.Extract(undefined, 0, 8).Contains(TermContents.Undefined)).IsTrue();
			await Assert.That(undefined.Contains(TermContents.StackAddress)).IsFalse();
			await Assert.That(factory.IsZero(stack).Contains(TermContents.StackAddress)).IsTrue();
			await Assert.That(factory.IsZero(runtime).Contains(TermContents.RuntimeValue)).IsTrue();
			await Assert.That(factory.IsZero(load).Contains(TermContents.Load)).IsTrue();
			await Assert.That(undefined.Contains(TermContents.Symbol)).IsTrue();
			await Assert.That(load.Contains(TermContents.Inexpressible)).IsFalse();
		}
	}

	[Test]
	public async Task AReferenceIsNotANumber()
	{
		Term a = factory.Argument(0, game.Unit);
		Term b = factory.Argument(1, game.Unit);
		Term either = factory.IfThenElse(factory.Unknown(1), a, factory.Null());

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(a, factory.Constant(16, 64)).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.Truncate(a, 32).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.Less(false, a, b).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.ShiftRight(either, factory.Constant(3, 8)).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.Equal(a, factory.Constant(5, 64)).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.IfThenElse(factory.Unknown(1), a, factory.Constant(5, 64)).Contains(TermContents.ReferenceArithmetic)).IsTrue();
			await Assert.That(factory.IsZero(a).Contains(TermContents.ReferenceArithmetic)).IsFalse();
			await Assert.That(factory.Equal(a, b).Contains(TermContents.ReferenceArithmetic)).IsFalse();
			await Assert.That(factory.IsZero(factory.Subtract(a, b)).Contains(TermContents.ReferenceArithmetic)).IsFalse().Because("comparing two references by subtraction is still a comparison");
			await Assert.That(factory.Less(false, factory.Null(), a).Contains(TermContents.ReferenceArithmetic)).IsFalse().Because("cgt.un with null is a comparison");
			await Assert.That(either.IsReference).IsTrue();
			await Assert.That(factory.Concat(factory.Extract(a, 32, 32), factory.Truncate(a, 32))).IsSameReferenceAs(a);
			await Assert.That(factory.Add(factory.Argument(2, game.Int64), factory.Constant(16, 64)).Contains(TermContents.ReferenceArithmetic)).IsFalse();
		}
	}

	[Test]
	public async Task EveryThreadGetsTheSameTerms()
	{
		string[] results = new string[32];
		Parallel.For(0, results.Length, i =>
		{
			TermFactory own = new(EngineLimits.Default);
			results[i] = string.Join('\n', SampleMethods.GetAll(game).Select(s => string.Join(';', s.Lift(own).Blocks[0].Effects) + own.Count + own.Work));
		});

		await Assert.That(results.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(1);
	}

	[Test]
	public async Task LimitsStopTheMethod()
	{
		EngineLimits limits = EngineLimits.Default;

		using (Assert.Multiple())
		{
			await Assert.That(Exceed(limits with { Terms = 100 })).IsEqualTo(StubReason.TermLimit);
			await Assert.That(Exceed(limits with { TermDepth = 50 })).IsEqualTo(StubReason.TermDepthLimit);
			await Assert.That(Exceed(limits with { TermWork = 150 })).IsEqualTo(StubReason.WorkLimit);
		}
	}

	[Test]
	public async Task ASharedValueIsVisitedOnce()
	{
		// Each step uses the last one twice, so a walk without memory would take 2^150 steps.
		Term term = factory.Unknown(64);
		for (int i = 1; i <= 150; i++)
		{
			term = factory.IfThenElse(factory.Unknown(1, i), factory.Multiply(term, term), factory.ShiftRight(term, factory.Unknown(8, i)));
		}
		Dictionary<Term, Term> replacements = [];
		replacements.Add(factory.Unknown(64), factory.Unknown(64, 1));

		Term slice = factory.Truncate(term, 32);
		Term replaced = factory.Substitute(term, replacements);

		using (Assert.Multiple())
		{
			await Assert.That(slice.Width).IsEqualTo(32);
			await Assert.That(replaced).IsNotSameReferenceAs(term);
			await Assert.That(factory.Count).IsLessThan(10000);
		}
	}

	[Test]
	public async Task SubstitutionBringsTheResultIntoNormalForm()
	{
		Term x = factory.Unknown(32);
		Term y = factory.Unknown(32, 1);
		Dictionary<Term, Term> replacements = [];
		replacements.Add(y, factory.Negate(x));

		using (Assert.Multiple())
		{
			await Assert.That(factory.Substitute(factory.Add(x, y), replacements)).IsSameReferenceAs(factory.Int32(0));
			await Assert.That(factory.Substitute(x, replacements)).IsSameReferenceAs(x);
			await Assert.That(factory.Substitute(factory.Multiply(y, y), replacements)).IsSameReferenceAs(factory.Multiply(x, x));
		}
	}

	[Test]
	public async Task WrongWidthsAreRefused()
	{
		Term x = factory.Unknown(32);
		Term wide = factory.Unknown(64);
		Dictionary<Term, Term> replacements = [];
		replacements.Add(x, wide);

		using (Assert.Multiple())
		{
			await Assert.That(() => factory.Add(x, wide)).Throws<ArgumentException>();
			await Assert.That(() => factory.Extract(x, 8, 32)).Throws<ArgumentException>();
			await Assert.That(() => factory.ZeroExtend(wide, 32)).Throws<ArgumentException>();
			await Assert.That(() => factory.Not(x)).Throws<ArgumentException>();
			await Assert.That(() => factory.Substitute(factory.Negate(x), replacements)).Throws<ArgumentException>();
			await Assert.That(() => factory.Concat(wide, wide, x)).Throws<ArgumentException>();
			await Assert.That(() => factory.Load(factory.Memory(0, 0), wide, game.Point)).Throws<ArgumentException>();
		}
	}

	[Test]
	public async Task TextsAreShortAndTheSameEveryTime()
	{
		Term x = factory.Unknown(32);
		Term large = x;
		for (int i = 0; i < 100; i++)
		{
			large = factory.Multiply(large, factory.Add(large, factory.Int32(i + 1)));
		}

		using (Assert.Multiple())
		{
			await Assert.That(factory.Add(factory.Negate(x), factory.Int32(-3)).ToString()).IsEqualTo("(-1*symbol32.0 + -3)");
			await Assert.That(factory.Extract(x, 8, 8).ToString()).IsEqualTo("Extract:8[8](symbol32.0)");
			await Assert.That(large.ToString().Length).IsLessThan(2000);
		}
	}

	[Test]
	public async Task RepeatedSquaringReachesALimit()
	{
		// Sixty squarings are sixty instructions, but the product would have 2^60 factors.
		Term product = factory.Unknown(32);
		StubReason? reason = null;
		try
		{
			for (int i = 0; i < 60; i++)
			{
				product = factory.Multiply(product, product);
			}
		}
		catch (StubException exception)
		{
			reason = exception.Reason;
		}

		await Assert.That(reason).IsEqualTo(StubReason.WorkLimit);
	}

	private static StubReason? Exceed(EngineLimits limits)
	{
		TermFactory factory = new(limits);
		try
		{
			Term term = factory.Unknown(32);
			for (int i = 1; i < 1000; i++)
			{
				term = factory.ShiftRight(term, factory.Unknown(8, i));
			}
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	/// <summary>
	/// Most requests are for terms that exist, and with many threads the garbage of all others would cost more than the work.
	/// </summary>
	[Test]
	public async Task AskingForAnExistingTermAllocatesNothing()
	{
		Term a = factory.Argument(0, game.Int32);
		Term b = factory.Argument(1, game.Int32);
		Term product = factory.Intern(TermKind.Multiply, 32, [a, b]);
		Term constant = factory.Constant(5, 32);

		long before = GC.GetAllocatedBytesForCurrentThread();
		bool areSame = factory.Intern(TermKind.Multiply, 32, [a, b]) == product && factory.Constant(5, 32) == constant;
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

		using (Assert.Multiple())
		{
			await Assert.That(areSame).IsTrue();
			await Assert.That(allocated).IsEqualTo(0);
		}
	}

	[Test]
	public async Task ManyTermsAreFoundAgain()
	{
		const int Count = 5000;
		Term[] constants = [.. Enumerable.Range(0, Count).Select(i => factory.Constant((UInt128)i << 60, 128))];

		using (Assert.Multiple())
		{
			await Assert.That(factory.Count).IsEqualTo(Count);
			await Assert.That(constants.Select(c => c.Id).SequenceEqual(Enumerable.Range(1, Count))).IsTrue();
			await Assert.That(Enumerable.Range(0, Count).All(i => factory.Constant((UInt128)i << 60, 128) == constants[i])).IsTrue();
			await Assert.That(factory.Count).IsEqualTo(Count);
		}
	}

	/// <summary>
	/// The registers after a call are undefined. There is no term for one until it is read, and then it is the same in all copies.
	/// </summary>
	[Test]
	public async Task AnUndefinedRegisterIsOnlyATermIfItIsRead()
	{
		RegisterValue first = new(factory);
		RegisterValue second = new(factory);
		RegisterValue copy = first;
		int count = factory.Count;

		using (Assert.Multiple())
		{
			await Assert.That(count).IsEqualTo(0);
			await Assert.That(first.IsSameUnread(copy)).IsTrue();
			await Assert.That(first.IsSameUnread(second)).IsFalse();
			await Assert.That(copy.Get(factory, 64)).IsSameReferenceAs(first.Get(factory, 64));
			await Assert.That(copy.Get(factory, 64).Kind).IsEqualTo(TermKind.Undefined);
			await Assert.That(second.Get(factory, 64)).IsNotSameReferenceAs(first.Get(factory, 64));
			await Assert.That(first.IsSameUnread(copy)).IsFalse().Because("both have a term now, which is what to compare");
			await Assert.That(first.IsSameUndefined(copy)).IsTrue();
			await Assert.That(first.IsSameUndefined(second)).IsFalse();
		}
	}

	/// <summary>
	/// On one way somebody has read the register and on the other one nobody has. It is still the same value.
	/// </summary>
	[Test]
	public async Task ReadingAnUndefinedRegisterDoesNotChangeIt()
	{
		RegisterValue first = new(factory);
		RegisterValue copy = first;
		RegisterValue known = new(factory.Constant(5, 64));
		copy.Get(factory, 64);

		using (Assert.Multiple())
		{
			await Assert.That(first.IsUnread).IsTrue();
			await Assert.That(copy.IsUnread).IsFalse();
			await Assert.That(first.IsSameUndefined(copy)).IsTrue();
			await Assert.That(copy.IsSameUndefined(first)).IsTrue();
			await Assert.That(known.IsSameUndefined(known)).IsFalse();
			await Assert.That(known.IsSameUndefined(first)).IsFalse();
			await Assert.That(known.IsSameAs(known)).IsTrue();
			await Assert.That(known.IsSameAs(first)).IsFalse();
			await Assert.That(first.IsSameAs(copy)).IsTrue();
		}
	}
}
