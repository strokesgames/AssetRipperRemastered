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
}
