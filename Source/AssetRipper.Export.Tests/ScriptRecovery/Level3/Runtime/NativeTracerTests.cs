using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class NativeTracerTests
{
	private readonly HandmadeImage image = new(NativePlatform.Windows);

	private NativeFunctionTrace Trace(Action<Assembler> body, params ulong[] functions)
	{
		ulong address = image.AddFunction(99, body);
		CodeRunReader code = new(image);
		NativeTracer tracer = new(code, image, new NoReturnAnalysis(code, image, image, image.Managed.Contains), image.Platform);
		return tracer.Trace(address, functions.Contains);
	}

	private static Term Entry(NativeFunctionTrace trace, Register register)
	{
		return trace.Terms.Runtime(new EntryRegister(register), 64);
	}

	[Test]
	public async Task ArgumentsAreFollowedThroughRegistersAndTheStack()
	{
		ulong callee = image.AddFunction(0, c => c.ret());
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(__[rsp + 8], rbx);
			c.push(rdi);
			c.sub(rsp, 48);
			c.mov(rdi, rcx);
			c.mov(__[rsp + 40], rdx);
			c.lea(rcx, __[rdi + 24]);
			c.call(callee);
			c.mov(rdx, __[rsp + 40]);
			c.mov(rcx, rdi);
			c.call(callee);
			c.add(rsp, 48);
			c.pop(rdi);
			c.mov(rbx, __[rsp + 8]);
			c.ret();
		});

		NativePath path = trace.Paths.Single();
		NativeCall[] calls = [.. path.Calls];
		using (Assert.Multiple())
		{
			await Assert.That(path.End).IsEqualTo(NativePathEnd.Returns);
			await Assert.That(path.Value).IsEqualTo(calls[1].Result);
			await Assert.That(calls[0].Arguments[0]).IsEqualTo(trace.Terms.Add(Entry(trace, Register.RCX), trace.Terms.Constant(24, 64)));
			await Assert.That(calls[1].Arguments[0]).IsEqualTo(Entry(trace, Register.RCX));
			await Assert.That(calls[1].Arguments[1]).IsEqualTo(Entry(trace, Register.RDX));
			await Assert.That(calls[1].Arguments[2].Kind).IsEqualTo(TermKind.Undefined).Because("the first call may have changed r8");
		}
	}

	[Test]
	public async Task AStackSlotWhoseAddressIsPassedOnIsForgotten()
	{
		ulong callee = image.AddFunction(0, c => c.ret());
		NativeFunctionTrace trace = Trace(c =>
		{
			c.sub(rsp, 56);
			c.mov(__[rsp + 40], rcx);
			c.lea(rcx, __[rsp + 48]);
			c.call(callee);
			c.mov(rax, __[rsp + 40]);
			c.add(rsp, 56);
			c.ret();
		});

		await Assert.That(trace.Paths.Single().Value!.Kind).IsEqualTo(TermKind.Undefined);
	}

	[Test]
	public async Task OnlyWritesOutsideOfTheFrameAreEvents()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(__[rsp + 8], rcx);
			c.mov(__[rsp + 32], rdx);
			c.mov(__[rsp + 40], r8);
			c.push(rcx);
			c.mov(__[rsp + 72], r9);
			c.mov(rax, __[rsp + 72]);
			c.pop(rcx);
			c.ret();
		});

		NativePath path = trace.Paths.Single();
		using (Assert.Multiple())
		{
			await Assert.That(path.Events.Cast<NativeStore>().Select(s => s.Value).SequenceEqual([Entry(trace, Register.R8), Entry(trace, Register.R9)])).IsTrue();
			await Assert.That(path.Value).IsEqualTo(Entry(trace, Register.R9));
		}
	}

	[Test]
	public async Task BothWaysOfABranchAreFollowedWithTheirCondition()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			Label isZero = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(isZero);
			c.mov(eax, 1);
			c.ret();
			c.Label(ref isZero);
			c.xor(eax, eax);
			c.ret();
		});

		Term isZero = trace.Terms.IsZero(trace.Terms.Truncate(Entry(trace, Register.RCX), 32));
		using (Assert.Multiple())
		{
			await Assert.That(trace.IsComplete).IsTrue();
			await Assert.That(trace.Paths.Length).IsEqualTo(2);
			foreach (NativePath path in trace.Paths)
			{
				Term condition = ((NativeCondition)path.Events.Single()).Condition;
				await Assert.That(condition).IsEqualTo(path.Value!.IsZero ? isZero : trace.Terms.Not(isZero));
			}
		}
	}

	[Test]
	public async Task ABranchThatIsAlwaysTakenHasOneWay()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			Label isZero = c.CreateLabel();
			c.xor(eax, eax);
			c.test(eax, eax);
			c.je(isZero);
			c.int3();
			c.Label(ref isZero);
			c.ret();
		});

		await Assert.That(trace.Paths.Single()).IsEqualTo(new NativePath([], NativePathEnd.Returns, trace.Terms.Constant(0, 64)), EqualityComparer<NativePath>.Create((a, b) => a!.End == b!.End && a.Value == b.Value));
	}

	[Test]
	public async Task ALoopIsNotFollowedToTheEnd()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			Label next = c.CreateLabel();
			c.Label(ref next);
			c.dec(ecx);
			c.jne(next);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(trace.IsComplete).IsFalse();
			await Assert.That(trace.ReturningPaths.Count()).IsEqualTo(1);
		}
	}

	[Test]
	public async Task AFunctionWithTooManyBranchesHasNoPaths()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			for (int i = 0; i < 8; i++)
			{
				Label skip = c.CreateLabel();
				c.cmp(ecx, i);
				c.je(skip);
				c.inc(eax);
				c.Label(ref skip);
			}
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(trace.Paths).IsEmpty();
			await Assert.That(trace.IsComplete).IsFalse();
		}
	}

	[Test]
	public async Task ReadingTheSamePlaceAfterAStoreGivesAnotherValue()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(rax, __[rcx + 16]);
			c.mov(__dword_ptr[rdx], 0);
			c.sub(rax, __[rcx + 16]);
			c.ret();
		});

		NativePath path = trace.Paths.Single();
		using (Assert.Multiple())
		{
			await Assert.That(path.Value!.IsZero).IsFalse();
			await Assert.That(path.Events.Single()).IsTypeOf<NativeStore>();
		}
	}

	[Test]
	public async Task AddingZeroUnderALockIsARead()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.xor(eax, eax);
			c.@lock.xadd(__[rcx], rax);
			c.ret();
		});

		NativePath path = trace.Paths.Single();
		using (Assert.Multiple())
		{
			await Assert.That(path.Events).IsEmpty();
			await Assert.That(path.Value!.Tag).IsEqualTo(new LoadedValue(Entry(trace, Register.RCX), 8, 0));
		}
	}

	[Test]
	public async Task AddingSomethingUnderALockIsAStore()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(eax, 1);
			c.@lock.xadd(__[rcx], rax);
			c.ret();
		});

		await Assert.That(trace.Paths.Single().Events.Single()).IsTypeOf<NativeStore>();
	}

	[Test]
	public async Task AnUnknownInstructionMakesItsResultsUndefined()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(r8, rcx);
			c.popcnt(rcx, rcx);
			c.movups(__xmmword_ptr[rdx + 32], xmm3);
			c.lea(rax, __[rcx + r8]);
			c.ret();
		});

		NativePath path = trace.Paths.Single();
		NativeStore store = (NativeStore)path.Events.Single();
		using (Assert.Multiple())
		{
			await Assert.That(path.Value!.Contains(TermContents.Undefined)).IsTrue();
			await Assert.That(store.Size).IsEqualTo(16);
			await Assert.That(NativeFunctionTrace.TryGetEntryOffset(store.Address, Register.RDX, out long offset) && offset == 32).IsTrue();
		}
	}

	[Test]
	public async Task WritingAPartOfARegisterKeepsOrClearsTheRest()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.mov(rax, rcx);
			c.mov(al, 5);
			c.mov(__[rdx], rax);
			c.mov(eax, eax);
			c.ret();
		});

		TermFactory terms = trace.Terms;
		Term entry = Entry(trace, Register.RCX);
		Term changed = terms.Concat(terms.Extract(entry, 8, 56), terms.Constant(5, 8));
		using (Assert.Multiple())
		{
			await Assert.That(((NativeStore)trace.Paths.Single().Events.Single()).Value).IsEqualTo(changed);
			await Assert.That(trace.Paths.Single().Value).IsEqualTo(terms.ZeroExtend(terms.Truncate(changed, 32), 64));
		}
	}

	[Test]
	public async Task AJumpToAKnownFunctionIsACall()
	{
		ulong callee = image.AddFunction(0, c =>
		{
			c.xor(eax, eax);
			c.ret();
		});
		void Body(Assembler c)
		{
			c.lea(rcx, __[rcx + 8]);
			c.jmp(callee);
		}
		NativeFunctionTrace known = Trace(Body, callee);
		NativeCall call = known.Paths.Single().Calls.Single();

		using (Assert.Multiple())
		{
			await Assert.That(call.Target).IsEqualTo(callee);
			await Assert.That(known.Paths.Single().Value).IsEqualTo(call.Result);
		}
	}

	[Test]
	public async Task AnUnbalancedStackHasNoKnownEnd()
	{
		NativeFunctionTrace trace = Trace(c =>
		{
			c.push(rcx);
			c.ret();
		});

		await Assert.That(trace.Paths.Single().End).IsEqualTo(NativePathEnd.Unknown);
	}

	/// <summary>
	/// Whoever looks for something says what cannot belong to it, so that most functions are given up after a few instructions.
	/// </summary>
	[Test]
	public async Task AFunctionThatIsNotOfInterestHasNoPaths()
	{
		ulong address = image.AddFunction(7, c =>
		{
			Label isZero = c.CreateLabel();
			c.test(ecx, ecx);
			c.je(isZero);
			c.mov(__[rdx], ecx);
			c.ret();
			c.Label(ref isZero);
			c.ret();
		});
		CodeRunReader code = new(image);
		NativeTracer tracer = new(code, image, new NoReturnAnalysis(code, image, image, image.Managed.Contains), image.Platform);
		List<int> starts = [];

		NativeFunctionTrace all = tracer.Trace(address, _ => false, (events, end) =>
		{
			starts.Add(end is null ? events.Length : -events.Length);
			return true;
		});
		NativeFunctionTrace withoutStores = tracer.Trace(address, _ => false, (events, end) => events is not [.., NativeStore]);
		NativeFunctionTrace withoutEnds = tracer.Trace(address, _ => false, (events, end) => end is null);
		NativeFunctionTrace withOnePath = tracer.Trace(address, _ => false, null, 1);
		NativeFunctionTrace withTwoPaths = tracer.Trace(address, _ => false, null, 2);

		using (Assert.Multiple())
		{
			await Assert.That(all.Paths.Length).IsEqualTo(2);
			await Assert.That(starts.Order().SequenceEqual([-2, -1, 0, 1, 1])).IsTrue().Because("every start of every path is looked at");
			await Assert.That(withoutStores.Paths).IsEmpty();
			await Assert.That(withoutEnds.Paths).IsEmpty();
			await Assert.That(withOnePath.Paths).IsEmpty();
			await Assert.That(withTwoPaths.Paths.Length).IsEqualTo(2);
		}
	}
}
