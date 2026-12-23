using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The functions of the C runtime have no names in a game, so their code has to say which ones they are.
/// </summary>
internal class MathLibraryTests
{
	private const int Ceiling = 1;
	private const int Floor = 2;
	private const int Other = 3;
	private const ulong Flag = 0x180200800;

	private readonly HandmadeImage image = new(NativePlatform.Windows);

	public MathLibraryTests()
	{
		image.AddFunction(Ceiling, c =>
		{
			c.roundsd(xmm0, xmm0, 10);
			c.ret();
		});
		image.AddFunction(Floor, c =>
		{
			c.roundsd(xmm0, xmm0, 9);
			c.ret();
		});
		image.AddFunction(Other, c =>
		{
			c.roundsd(xmm0, xmm0, 8);
			c.ret();
		});
	}

	[Test]
	public async Task AFunctionIsKnownByItsCode()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(Ceiling)).IsEqualTo(new NativeNumberFunction(NumberFunction.Ceiling, 64));
			await Assert.That(Find(Floor)).IsEqualTo(new NativeNumberFunction(NumberFunction.Floor, 64));
			await Assert.That(Find(Other)).IsNull().Because("it rounds in another way");
			await Assert.That(new MathLibrary(image).Find(Flag)).IsNull().Because("that is no code");
		}
	}

	/// <summary>
	/// The code can be right up to the last byte, but the library function would end there.
	/// </summary>
	[Test]
	public async Task AFunctionHasToEndWhereTheOtherOneDoes()
	{
		image.AddFunction(20, c =>
		{
			c.roundsd(xmm0, xmm0, 10);
			c.nop();
			c.ret();
		});

		await Assert.That(Find(20)).IsNull();
	}

	/// <summary>
	/// The runtime for new processors has two versions of each function and one that chooses.
	/// </summary>
	[Test]
	public async Task AFunctionThatChoosesIsKnownIfBothOthersAreTheSame()
	{
		AddChoice(10, Ceiling, Ceiling);
		AddChoice(11, Ceiling, Floor);
		AddChoice(12, Ceiling, Other);
		image.AddFunction(13, c =>
		{
			c.CompareGlobal(Flag, 3);
			c.jge(HandmadeImage.GetFunction(Ceiling));
			c.jmp(HandmadeImage.GetFunction(Ceiling));
		});

		using (Assert.Multiple())
		{
			await Assert.That(Find(10)).IsEqualTo(new NativeNumberFunction(NumberFunction.Ceiling, 64));
			await Assert.That(Find(11)).IsNull();
			await Assert.That(Find(12)).IsNull();
			await Assert.That(Find(13)).IsNull().Because("it asks for something else");
		}
	}

	/// <summary>
	/// Only what the linker writes may differ: the distance to a constant and to other functions.
	/// </summary>
	[Test]
	public async Task TheHashLeavesOutAddressesOnly()
	{
		string? expected = GetHash(0x1000, 0x5000, 0x9000, 3, 0x40);

		using (Assert.Multiple())
		{
			await Assert.That(expected).IsNotNull();
			await Assert.That(GetHash(0x2000, 0x5000, 0x9000, 3, 0x40)).IsEqualTo(expected).Because("the function is somewhere else");
			await Assert.That(GetHash(0x1000, 0x6000, 0x9000, 3, 0x40)).IsEqualTo(expected).Because("the constant is somewhere else");
			await Assert.That(GetHash(0x1000, 0x5000, 0xA000, 3, 0x40)).IsEqualTo(expected).Because("the called function is somewhere else");
			await Assert.That(GetHash(0x1000, 0x5000, 0x9000, 4, 0x40)).IsNotEqualTo(expected).Because("another number is compared");
			await Assert.That(GetHash(0x1000, 0x5000, 0x9000, 3, 0x48)).IsNotEqualTo(expected).Because("another place of the stack is read");
			await Assert.That(GetHash(0x1000, 0x5000, 0x9000, 3, 0x40, true)).IsNotEqualTo(expected).Because("a jump inside of the function leads to another place");
		}
	}

	[Test]
	public async Task NoCodeBelongsToTwoFunctions()
	{
		MathFingerprint[] all = [.. Enumerable.Range(0, ushort.MaxValue + 1).SelectMany(s => MathFingerprints.Find((ushort)s))];

		using (Assert.Multiple())
		{
			await Assert.That(all).IsNotEmpty();
			await Assert.That(all.Select(f => (f.Length, f.Hash)).Distinct().Count()).IsEqualTo(all.Length);
			await Assert.That(all.All(f => f.Hash.Length == 2 * MathFingerprint.HashSize)).IsTrue();
		}
	}

	[Test]
	public async Task CodeThatEndsInAnInstructionHasNoHash()
	{
		byte[] code = [0x66, 0x0F, 0x3A, 0x0B, 0xC0, 0x0A, 0xC3];

		using (Assert.Multiple())
		{
			await Assert.That(MathLibrary.GetHash(code, 0x1000)).IsNotNull();
			await Assert.That(MathLibrary.GetHash(code.AsSpan(0, 5), 0x1000)).IsNull();
		}
	}

	private NativeNumberFunction? Find(int number)
	{
		return new MathLibrary(image).Find(HandmadeImage.GetFunction(number));
	}

	private void AddChoice(int number, int first, int second)
	{
		image.AddFunction(number, c =>
		{
			c.CompareGlobal(Flag, 2);
			c.jge(HandmadeImage.GetFunction(first));
			c.jmp(HandmadeImage.GetFunction(second));
		});
	}

	/// <summary>
	/// The hash of a function with a constant, a call, a value on the stack and a long jump inside.
	/// </summary>
	private static string? GetHash(ulong address, ulong constant, ulong callee, int number, int offset, bool isLonger = false)
	{
		Assembler assembler = new(64);
		Label end = assembler.CreateLabel();
		assembler.PreferShortBranch = false;
		assembler.AddGlobal(xmm0, constant);
		assembler.cmp(ecx, number);
		assembler.mov(rax, __qword_ptr[rsp + offset + 0x100]);
		if (isLonger)
		{
			assembler.nop();
		}
		assembler.je(end);
		assembler.call(callee);
		if (!isLonger)
		{
			assembler.nop();
		}
		assembler.Label(ref end);
		assembler.ret();
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), address);
		return MathLibrary.GetHash(stream.ToArray(), address);
	}
}
