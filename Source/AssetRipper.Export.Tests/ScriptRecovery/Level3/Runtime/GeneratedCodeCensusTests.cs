using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class GeneratedCodeCensusTests
{
	private readonly HandmadeImage image = new(NativePlatform.Windows);
	private readonly ulong helper = HandmadeImage.GetFunction(50);

	private GeneratedCodeCensus Take(params Action<Assembler>[] bodies)
	{
		for (int i = 0; i < bodies.Length; i++)
		{
			image.AddManaged(i, bodies[i]);
		}
		return GeneratedCodeCensus.Take(image, image, [.. image.Managed.Order()], a => image.MethodInfos.TryGetValue(a, out NativeRegister register) ? register : null);
	}

	[Test]
	public async Task TheFirstArgumentIsFollowedToTheCall()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		ulong text = image.AddSlot(MetadataUsageKind.String, 1);
		CallTargetUse use = Take(c =>
		{
			c.LoadAddress(rcx, type);
			c.call(helper);
			c.LoadGlobal(rbx, type);
			c.mov(rcx, rbx);
			c.call(helper);
			c.mov(rcx, rbx);
			c.call(helper);
			c.LoadGlobal(rcx, text);
			c.call(helper);
			c.LoadAddress(rcx, type + 4);
			c.call(helper);
			c.call(helper);
			c.ret();
		}).Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.Calls).IsEqualTo(6);
			await Assert.That(use.SlotAddresses).IsEqualTo(1);
			await Assert.That(use.Classes).IsEqualTo(2);
			await Assert.That(use.OtherMetadata).IsEqualTo(1);
			await Assert.That(use.OtherConstants).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ARegisterThatDependsOnTheWayIsNotKnown()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		CallTargetUse use = Take(c =>
		{
			Label skip = c.CreateLabel();
			c.LoadGlobal(rcx, type);
			c.test(edx, edx);
			c.je(skip);
			c.mov(rcx, r8);
			c.Label(ref skip);
			c.call(helper);
			c.ret();
		}, c =>
		{
			// The part behind the return can only be reached by the jump.
			Label far = c.CreateLabel();
			c.LoadGlobal(rcx, type);
			c.test(edx, edx);
			c.je(far);
			c.ret();
			c.Label(ref far);
			c.jmp(helper);
		}).Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.Calls).IsEqualTo(2);
			await Assert.That(use.Classes).IsEqualTo(1);
		}
	}

	/// <summary>
	/// Two ways that lead to the same place leave the same class in one register and different ones in another.
	/// </summary>
	[Test]
	public async Task WhatAllWaysHaveInCommonIsKnown()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		GeneratedCodeCensus census = Take(c =>
		{
			Label skip = c.CreateLabel();
			Label done = c.CreateLabel();
			c.LoadGlobal(rbx, type);
			c.mov(rcx, rbx);
			c.test(edx, edx);
			c.je(done);
			c.test(r8d, r8d);
			c.je(skip);
			c.mov(rcx, r8);
			c.jmp(done);
			c.Label(ref skip);
			c.nop();
			c.Label(ref done);
			c.call(helper);
			c.mov(rcx, rbx);
			c.call(helper);
			c.ret();
		}, c =>
		{
			// The second round of a loop comes from below.
			Label again = c.CreateLabel();
			c.LoadGlobal(rbx, type);
			c.Label(ref again);
			c.mov(rcx, rbx);
			c.call(helper);
			c.mov(rbx, rax);
			c.test(eax, eax);
			c.jne(again);
			c.ret();
		});

		await Assert.That(census.Calls[helper].Calls).IsEqualTo(3);
		await Assert.That(census.Calls[helper].Classes).IsEqualTo(1);
	}

	[Test]
	public async Task SharedCodeShowsWhereItsContextsAre()
	{
		for (int i = 0; i < 2; i++)
		{
			image.MethodInfos.Add(HandmadeImage.GetFunction(i), Register.RDX);
		}
		GeneratedCodeCensus census = Take(c =>
		{
			c.mov(rax, __[rdx + 32]);
			c.mov(rcx, __[rax + 192]);
			c.mov(rax, __[rcx + 8]);
			c.ret();
		}, c =>
		{
			Label isReady = c.CreateLabel();
			c.push(rbx);
			c.sub(rsp, 32);
			c.mov(rbx, rdx);
			c.cmp(__qword_ptr[rdx + 56], 0);
			c.jne(isReady);
			c.mov(rcx, rdx);
			c.call(helper);
			c.Label(ref isReady);
			c.mov(rax, __[rbx + 56]);
			c.mov(rax, __[rax + 16]);
			c.add(rsp, 32);
			c.pop(rbx);
			c.ret();
		}, c =>
		{
			// Nothing says that this register has a MethodInfo.
			c.mov(rax, __[rdx + 40]);
			c.mov(rcx, __[rax + 8]);
			c.mov(rax, __[rcx + 8]);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(census.ClassContexts.Single()).IsEqualTo(new KeyValuePair<ClassContextAccess, int>(new ClassContextAccess(32, 192), 1));
			await Assert.That(census.MethodContexts.Where(p => p.Key != 32).Single()).IsEqualTo(new KeyValuePair<int, int>(56, 1));
			await Assert.That(census.Calls[helper].SkippedByPointer.Single()).IsEqualTo(new KeyValuePair<int, int>(56, 1));
			await Assert.That(census.Calls[helper].SkippedByPointerOfMethod.Single()).IsEqualTo(new KeyValuePair<int, int>(56, 1));
		}
	}

	[Test]
	public async Task ACallCountsAsSkippedOnlyIfTheNumberIsZero()
	{
		CallTargetUse use = Take(c =>
		{
			Label skip = c.CreateLabel();
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.jne(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}, c =>
		{
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.je(helper);
			c.ret();
		}, c =>
		{
			Label skip = c.CreateLabel();
			c.cmp(__dword_ptr[rcx + 100], 0);
			c.je(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}, c =>
		{
			Label skip = c.CreateLabel();
			c.cmp(__dword_ptr[rdx + 200], 0);
			c.jne(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}).Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.Calls).IsEqualTo(4);
			await Assert.That(use.SkippedByOffset.Count).IsEqualTo(1);
			await Assert.That(use.SkippedByOffset[224]).IsEqualTo(2);
		}
	}

	[Test]
	public async Task TheBitThatIsTestedBeforeACallIsCounted()
	{
		CallTargetUse use = Take(c =>
		{
			Label skip = c.CreateLabel();
			c.test(__byte_ptr[rcx + 303], 2);
			c.je(skip);
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.jne(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}, c =>
		{
			Label skip = c.CreateLabel();
			c.test(__byte_ptr[rdx + 303], 2);
			c.je(skip);
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.jne(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}, c =>
		{
			Label skip = c.CreateLabel();
			c.test(__byte_ptr[rcx + 303], 6);
			c.je(skip);
			c.cmp(__dword_ptr[rcx + 224], 0);
			c.jne(skip);
			c.call(helper);
			c.Label(ref skip);
			c.ret();
		}).Calls[helper];

		using (Assert.Multiple())
		{
			await Assert.That(use.TestedBits.Count).IsEqualTo(1).Because("the others test another structure or two bits");
			await Assert.That(use.TestedBits[(303 * 8) + 1]).IsEqualTo(1);
			await Assert.That(use.SkippedByOffset[224]).IsEqualTo(3);
		}
	}

	[Test]
	public async Task AccessesBehindAClassAreCounted()
	{
		ulong type = image.AddSlot(MetadataUsageKind.Class, 1);
		GeneratedCodeCensus census = Take(c =>
		{
			c.LoadGlobal(rax, type);
			c.mov(rcx, __[rax + 184]);
			c.mov(eax, __dword_ptr[rcx + 8]);
			c.mov(__qword_ptr[rcx + 16], 0);
			c.ret();
		}, c =>
		{
			c.LoadGlobal(rax, type);
			c.mov(rax, __[rax + 184]);
			c.mov(eax, __dword_ptr[rax + 8]);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(census.StaticAccesses.Count).IsEqualTo(2);
			await Assert.That(census.StaticAccesses[new StaticAccess(type, 184, 8, 4)]).IsEqualTo(2);
			await Assert.That(census.StaticAccesses[new StaticAccess(type, 184, 16, 8)]).IsEqualTo(1);
		}
	}

	[Test]
	public async Task VirtualCallsShowBothHalvesOfAnEntry()
	{
		GeneratedCodeCensus census = Take(c =>
		{
			c.mov(rax, __[rcx]);
			c.mov(rdx, __[rax + 352]);
			c.jmp(__qword_ptr[rax + 344]);
		}, c =>
		{
			c.sub(rsp, 40);
			c.mov(rax, __[rcx]);
			c.mov(r9, __[rax + 328]);
			c.mov(rdx, __[rax + 336]);
			c.call(r9);
			c.add(rsp, 40);
			c.ret();
		}, c =>
		{
			// The pointer does not come from the class of an object.
			c.mov(rax, __[rcx + 24]);
			c.mov(rdx, __[rax + 48]);
			c.jmp(__qword_ptr[rax + 24]);
		});

		using (Assert.Multiple())
		{
			await Assert.That(census.VirtualEntries.Keys.Order().SequenceEqual([328, 344])).IsTrue();
			await Assert.That(census.VirtualMethodDistances.Single()).IsEqualTo(new KeyValuePair<int, int>(8, 2));
		}
	}
}
