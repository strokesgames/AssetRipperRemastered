using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

internal class StackFrameTests
{
	private readonly TermFactory terms = new(EngineLimits.Default);
	private readonly StackFrame frame = new(0x40);

	[Test]
	public async Task AValueCanBeReadInParts()
	{
		Term value = terms.Unknown(64);
		frame.Store(-0x10, value);

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -0x10, 8)).IsSameReferenceAs(value);
			await Assert.That(frame.Load(terms, -0x0C, 4)).IsSameReferenceAs(terms.Extract(value, 32, 32));
			await Assert.That(frame.Load(terms, -0x0F, 1)).IsSameReferenceAs(terms.Extract(value, 8, 8));
		}
	}

	[Test]
	public async Task PartsCanBeReadAsAWhole()
	{
		Term low = terms.Unknown(32, 0);
		Term high = terms.Unknown(32, 1);
		Term replaced = terms.Unknown(8);
		frame.Store(-8, low);
		frame.Store(-4, high);
		Term whole = frame.Load(terms, -8, 8);
		frame.Store(-6, replaced);

		using (Assert.Multiple())
		{
			await Assert.That(whole).IsSameReferenceAs(terms.Concat(high, low));
			await Assert.That(frame.Load(terms, -8, 8)).IsSameReferenceAs(terms.Concat(high, terms.Extract(low, 24, 8), replaced, terms.Truncate(low, 16)));
		}
	}

	[Test]
	public async Task WhatNobodyWroteIsUndefined()
	{
		Term value = terms.Unknown(32);
		frame.Store(-8, value);
		Term mixed = frame.Load(terms, -8, 8);

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -0x20, 8).Kind).IsEqualTo(TermKind.Undefined);
			await Assert.That(mixed.Contains(TermContents.Undefined)).IsTrue();
			await Assert.That(terms.Truncate(mixed, 32)).IsSameReferenceAs(value);
		}
	}

	[Test]
	public async Task ACalleeMayOverwriteItsArguments()
	{
		foreach (int offset in new[] { -0x40, -0x30, -0x20, -0x10 })
		{
			frame.Store(offset, terms.Unknown(64, -offset));
		}
		frame.Clobber(-0x30, 0x10);

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -0x40, 8).Kind).IsEqualTo(TermKind.Undefined).Because("it is below the stack pointer");
			await Assert.That(frame.Load(terms, -0x30, 8).Kind).IsEqualTo(TermKind.Undefined).Because("it is an argument");
			await Assert.That(frame.Load(terms, -0x20, 8)).IsSameReferenceAs(terms.Unknown(64, 0x20));
			await Assert.That(frame.Load(terms, -0x10, 8)).IsSameReferenceAs(terms.Unknown(64, 0x10));
		}
	}

	[Test]
	public async Task TheFrameOfTheCallerCannotBeWritten()
	{
		using (Assert.Multiple())
		{
			await Assert.That(() => frame.Store(0x38, terms.Unknown(64))).ThrowsNothing();
			await Assert.That(() => frame.Store(0x3C, terms.Unknown(64))).Throws<StubException>();
			await Assert.That(() => frame.Store(-4, terms.Unknown(64))).Throws<StubException>().Because("it reaches into the return address");
			await Assert.That(() => frame.Store(4, terms.Unknown(32))).Throws<StubException>();
		}
	}

	[Test]
	public async Task OnlyEqualBytesSurviveAMerge()
	{
		Term value = terms.Unknown(64);
		frame.Store(-8, value);
		frame.Store(-0x10, terms.Int32(5));
		frame.Store(-0x18, value);
		StackFrame other = frame.Clone();
		other.Store(-8, terms.Unknown(8));
		other.Store(-0x10, terms.Constant(5, 8));
		other.Store(-0x20, value);
		StackFrame merged = StackFrame.Merge(terms, frame, other);

		using (Assert.Multiple())
		{
			await Assert.That(merged.Load(terms, -7, 4)).IsSameReferenceAs(terms.Extract(value, 8, 32));
			await Assert.That(merged.Load(terms, -8, 1).Kind).IsEqualTo(TermKind.Undefined);
			await Assert.That(merged.Load(terms, -0x10, 4)).IsSameReferenceAs(terms.Int32(5)).Because("it has the same value in both");
			await Assert.That(merged.Load(terms, -0x18, 8)).IsSameReferenceAs(value);
			await Assert.That(merged.Load(terms, -0x20, 8).Kind).IsEqualTo(TermKind.Undefined);
			await Assert.That(frame.Load(terms, -8, 8)).IsSameReferenceAs(value).Because("a clone is independent");
		}
	}

	/// <summary>
	/// A store can begin and end in the middle of others, and it can leave both ends of a value that was there.
	/// </summary>
	[Test]
	public async Task AStoreCutsWhatWasThere()
	{
		Term wide = terms.Unknown(128);
		Term next = terms.Unknown(64, 1);
		Term narrow = terms.Unknown(16, 2);
		Term over = terms.Unknown(64, 3);
		frame.Store(-0x20, wide);
		frame.Store(-0x10, next);
		frame.Store(-0x1C, narrow);
		frame.Store(-0x14, over);

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -0x20, 4)).IsSameReferenceAs(terms.Truncate(wide, 32));
			await Assert.That(frame.Load(terms, -0x1C, 2)).IsSameReferenceAs(narrow);
			await Assert.That(frame.Load(terms, -0x1A, 6)).IsSameReferenceAs(terms.Extract(wide, 48, 48));
			await Assert.That(frame.Load(terms, -0x14, 8)).IsSameReferenceAs(over);
			await Assert.That(frame.Load(terms, -0x0C, 4)).IsSameReferenceAs(terms.Extract(next, 32, 32));
			await Assert.That(frame.GetRuns().SequenceEqual([(-0x20, -0x1C), (-0x1C, -0x1A), (-0x1A, -0x14), (-0x14, -0x0C), (-0x0C, -8)])).IsTrue();
			await Assert.That(frame.GetValues().SequenceEqual([wide, narrow, over, next])).IsTrue().Because("each value counts once");
		}
	}

	/// <summary>
	/// A structure that is copied with one instruction is read field by field behind a branch: one with a reference, one with undefined
	/// bytes between a <see cref="bool"/> and a number as in <c>float?</c>, and one with two integers.
	/// </summary>
	[Test]
	public async Task AStructureIsAlwaysDivided()
	{
		SampleGame game = new();
		StackFrame frame = new(0, 8);
		frame.Store(-0x30, terms.Concat(terms.Unknown(64), terms.StringLiteral("name")));
		frame.Store(-0x20, terms.Concat(terms.Unknown(32), terms.Undefined(24), terms.Unknown(8)));
		frame.Store(-0x18, terms.Concat(terms.Argument(1, game.Int32), terms.Argument(0, game.Int32)));

		await Assert.That(frame.GetRuns(false).SequenceEqual([(-0x30, -0x28), (-0x28, -0x20), (-0x20, -0x1F), (-0x1F, -0x1C), (-0x1C, -0x18), (-0x18, -0x14), (-0x14, -0x10)])).IsTrue();
	}

	/// <summary>
	/// Two numbers that were stored at once are one value for most methods: it is loaded in the same way behind a branch. Only a method with
	/// exception handlers needs them apart.
	/// </summary>
	[Test]
	public async Task AValueOfTwoPartsIsDividedOnRequest()
	{
		StackFrame frame = new(0, 8);
		Term first = terms.Unknown(32);
		Term second = terms.Unknown(32, 1);
		frame.Store(-0x20, terms.Concat(second, first));

		using (Assert.Multiple())
		{
			await Assert.That(frame.GetRuns(false).SequenceEqual([(-0x20, -0x18)])).IsTrue();
			await Assert.That(frame.GetRuns(true).SequenceEqual([(-0x20, -0x1C), (-0x1C, -0x18)])).IsTrue();
		}
	}

	/// <summary>
	/// Copies share what they know until one of them changes.
	/// </summary>
	[Test]
	public async Task CopiesOfACopyAreIndependent()
	{
		Term value = terms.Unknown(64);
		frame.Store(-8, value);
		StackFrame second = frame.Clone();
		StackFrame third = second.Clone();
		frame.Forget(-8, 8);
		second.Store(-8, terms.Int32(1));

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -8, 8).Kind).IsEqualTo(TermKind.Undefined);
			await Assert.That(second.Load(terms, -8, 4)).IsSameReferenceAs(terms.Int32(1));
			await Assert.That(second.Load(terms, -4, 4)).IsSameReferenceAs(terms.Extract(value, 32, 32));
			await Assert.That(third.Load(terms, -8, 8)).IsSameReferenceAs(value);
		}
	}

	[Test]
	public async Task ASimplerValueTakesThePlaceOfAChoice()
	{
		Term value = terms.Unknown(64);
		Term choice = terms.IfThenElse(terms.Equal(terms.Unknown(8, 1), terms.Constant(3, 8)), value, terms.Unknown(64, 2));
		frame.Store(-0x10, choice);
		frame.Store(-8, terms.Unknown(64, 3));
		StackFrame copy = frame.Clone();
		frame.Simplify(t => t == choice ? value : t);

		using (Assert.Multiple())
		{
			await Assert.That(frame.Load(terms, -0x10, 8)).IsSameReferenceAs(value);
			await Assert.That(frame.Load(terms, -8, 8)).IsSameReferenceAs(terms.Unknown(64, 3));
			await Assert.That(copy.Load(terms, -0x10, 8)).IsSameReferenceAs(choice);
		}
	}
}
