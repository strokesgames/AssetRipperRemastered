using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

internal class NoReturnAnalysisTests
{
	private readonly HandmadeImage image = new(NativePlatform.SystemV);

	private bool NeverReturns(int number)
	{
		return CreateAnalysis().NeverReturns(HandmadeImage.GetFunction(number));
	}

	private NoReturnAnalysis CreateAnalysis()
	{
		return new NoReturnAnalysis(new CodeRunReader(image), image, image, image.Managed.Contains);
	}

	private void AddReturn(int number)
	{
		image.AddFunction(number, c => c.ret());
	}

	private void AddTrap(int number)
	{
		image.AddFunction(number, c => c.int3());
	}

	[Test]
	public async Task AFunctionReturnsIfOnePathReturns()
	{
		AddReturn(0);
		AddTrap(1);
		image.AddFunction(2, c =>
		{
			Label isBad = c.CreateLabel();
			c.test(edi, edi);
			c.je(isBad);
			c.ret();
			c.Label(ref isBad);
			c.int3();
		});

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(0)).IsFalse();
			await Assert.That(NeverReturns(1)).IsTrue();
			await Assert.That(NeverReturns(2)).IsFalse();
		}
	}

	[Test]
	[Arguments("abort", true)]
	[Arguments("__cxa_throw", true)]
	[Arguments("malloc", false)]
	public async Task AnImportedFunctionIsKnownByItsName(string name, bool expected)
	{
		ulong pointer = image.AddImport(name);
		image.AddFunction(0, c =>
		{
			c.push(rax);
			c.CallThrough(pointer);
			c.ret();
		});
		image.AddFunction(1, c => c.JumpThrough(pointer));

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(0)).IsEqualTo(expected);
			await Assert.That(NeverReturns(1)).IsEqualTo(expected);
		}
	}

	[Test]
	public async Task WhatFollowsACallThatDoesNotReturnDoesNotMatter()
	{
		AddTrap(0);
		// The compiler leaves nothing behind the call, so the code runs into whatever comes next.
		image.AddFunction(1, c =>
		{
			c.push(rax);
			c.call(HandmadeImage.GetFunction(0));
			c.ret();
		});
		image.AddFunction(2, c =>
		{
			c.push(rax);
			c.call(HandmadeImage.GetFunction(1));
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(1)).IsTrue();
			await Assert.That(NeverReturns(2)).IsTrue();
		}
	}

	[Test]
	public async Task AFunctionThatCanThrowReturns()
	{
		// This is the shape of the function that creates objects. It was once taken for one that throws.
		AddTrap(0);
		image.AddFunction(1, c =>
		{
			Label isFull = c.CreateLabel();
			c.mov(rax, __[rdi]);
			c.test(rax, rax);
			c.je(isFull);
			c.ret();
			c.Label(ref isFull);
			c.call(HandmadeImage.GetFunction(0));
		});
		image.AddFunction(2, c => c.jmp(HandmadeImage.GetFunction(1)));

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(1)).IsFalse();
			await Assert.That(NeverReturns(2)).IsFalse();
		}
	}

	[Test]
	public async Task AFunctionThatCatchesItsExceptionReturns()
	{
		ulong pointer = image.AddImport("__cxa_throw");
		ulong resume = image.AddImport("_Unwind_Resume");
		foreach (int number in (int[])[0, 1, 2])
		{
			image.AddFunction(number, c =>
			{
				c.push(rax);
				c.CallThrough(pointer);
			});
		}
		AddReturn(3);
		image.AddFunction(4, c => c.CallThrough(resume));
		image.SetHandlers(HandmadeImage.GetFunction(0), HandmadeImage.GetFunction(3));
		image.SetHandlers(HandmadeImage.GetFunction(1), HandmadeImage.GetFunction(4));
		image.SetHandlers(HandmadeImage.GetFunction(2), default);

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(0)).IsFalse().Because("the handler returns");
			await Assert.That(NeverReturns(1)).IsTrue().Because("the handler only passes the exception on");
			await Assert.That(NeverReturns(2)).IsFalse().Because("nothing is known about its handlers");
		}
	}

	[Test]
	public async Task AnEndlessLoopDoesNotReturn()
	{
		image.AddFunction(0, c =>
		{
			Label start = c.CreateLabel();
			c.Label(ref start);
			c.pause();
			c.jmp(start);
		});

		await Assert.That(NeverReturns(0)).IsTrue();
	}

	[Test]
	public async Task AManagedMethodIsTakenToReturn()
	{
		image.AddManaged(0, c => c.int3());
		image.AddFunction(1, c =>
		{
			c.call(HandmadeImage.GetFunction(0));
			c.ret();
		});
		image.AddFunction(2, c => c.jmp(HandmadeImage.GetFunction(0)));

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(0)).IsFalse();
			await Assert.That(NeverReturns(1)).IsFalse();
			await Assert.That(NeverReturns(2)).IsFalse();
		}
	}

	[Test]
	public async Task WhatCannotBeFollowedReturns()
	{
		image.AddFunction(0, c => c.jmp(rax));
		image.AddFunction(1, c => c.jmp(HandmadeImage.GetFunction(50)));
		image.AddFunction(2, c => c.db(0x06));

		using (Assert.Multiple())
		{
			await Assert.That(NeverReturns(0)).IsFalse().Because("the target is not known");
			await Assert.That(NeverReturns(1)).IsFalse().Because("there is no code");
			await Assert.That(NeverReturns(2)).IsFalse().Because("the byte is no instruction");
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task TheOrderOfTheQuestionsDoesNotMatter(bool callsBack)
	{
		// Each function calls the next one, and some of them may call back. The last one stops the program.
		const int Length = 14;
		for (int i = 0; i < Length; i++)
		{
			int number = i;
			image.AddFunction(number, c =>
			{
				if (callsBack && number % 3 == 2)
				{
					c.call(HandmadeImage.GetFunction(number - 2));
				}
				c.call(HandmadeImage.GetFunction(number + 1));
				c.ret();
			});
		}
		AddTrap(Length);

		NoReturnAnalysis forward = CreateAnalysis();
		NoReturnAnalysis backward = CreateAnalysis();
		bool[] first = [.. Enumerable.Range(0, Length + 1).Select(i => forward.NeverReturns(HandmadeImage.GetFunction(i)))];
		bool[] second = [.. Enumerable.Range(0, Length + 1).Reverse().Select(i => backward.NeverReturns(HandmadeImage.GetFunction(i))).Reverse()];

		using (Assert.Multiple())
		{
			await Assert.That(first.SequenceEqual(second)).IsTrue();
			await Assert.That(first[Length - 1]).IsTrue();
			await Assert.That(first[0]).IsFalse().Because("the chain is longer than the search");
		}
	}
}
