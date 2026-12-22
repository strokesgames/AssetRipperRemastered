using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Iced.Intel;
using System.Buffers.Binary;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Compares the meaning of instructions with what the processor of the machine does.
/// </summary>
/// <remarks>
/// The environment variable <c>ASSETRIPPER_INSTRUCTION_ROUNDS</c> sets the number of inputs per sample for a longer run.
/// </remarks>
internal class InstructionTests
{
	private const string Requirement = "Runs x86-64 instructions, which needs 64-bit Windows.";
	private const int DefaultRounds = 200;
	private const ulong AllFlags = HostProcessor.CarryFlag | HostProcessor.ParityFlag | HostProcessor.ZeroFlag | HostProcessor.SignFlag | HostProcessor.OverflowFlag;
	private static readonly ulong[] SpecialIntegers =
	[
		0, 1, 2, 3, 7, 8, 9, 0x10, 0x1F, 0x20, 0x21, 0x3F, 0x40, 0x7F, 0x80, 0x81, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x10000,
		0x7FFFFFFF, 0x80000000, 0x80000001, 0xFFFFFF80, 0xFFFFFFFE, 0xFFFFFFFF, 0x100000000, 0x7FFFFFFFFFFFFFFF, 0x8000000000000000,
		0x8000000000000001, 0xFFFFFFFF00000000, 0xFFFFFFFFFFFFFF80, 0xFFFFFFFFFFFFFFFE, ulong.MaxValue,
	];
	private static readonly double[] SpecialNumbers =
	[
		0, -0.0, 1, -1, 0.5, -1.5, 2, 3, 1e-45, 1e-310, 1e10, -1e10, 1e30, 1e300, 2147483647, 2147483648, -2147483648, -2147483649, 4294967296,
		9.2233720368547758E+18, -9.2233720368547758E+18, float.MaxValue, float.Epsilon, double.PositiveInfinity, double.NegativeInfinity, double.NaN, 0.1, 1.0 / 3,
	];

	public static IEnumerable<string> GetNames()
	{
		return InstructionSamples.Names;
	}

	[Test]
	[MethodDataSource(nameof(GetNames))]
	public async Task TheMeaningIsThatOfTheProcessor(string name)
	{
		Skip.Unless(HostProcessor.IsAvailable, Requirement);
		InstructionSample sample = InstructionSamples.Get(name);
		InstructionModel model = new(sample.Assemble);
		HashSet<char> undefinedFlags = [];
		string? problem = null;
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_INSTRUCTION_ROUNDS"), out int value) ? value : DefaultRounds;
		using (HostProcessor processor = new(sample.Assemble))
		{
			Random random = new(name.Length);
			for (int i = 0; i < rounds && problem is null; i++)
			{
				(HostValues before, HostValues after) = CreateValues(random);
				processor.Run(after);
				problem = model.Compare(before, after, sample.IsFloat, undefinedFlags);
			}
		}

		using (Assert.Multiple())
		{
			await Assert.That(problem).IsNull();
			await Assert.That(Sort(undefinedFlags)).IsEqualTo(Sort(sample.UndefinedFlags)).Because("these flags are undefined");
		}
	}

	[Test]
	public async Task AWrongMeaningIsNoticed()
	{
		Skip.Unless(HostProcessor.IsAvailable, Requirement);
		using HostProcessor processor = new(c => c.add(eax, ecx));
		InstructionModel wrongModel = new(c => c.sub(eax, ecx));
		InstructionModel wrongFlags = new(c => c.lea(eax, __[rax + rcx]));
		InstructionModel rightModel = new(c => c.add(eax, ecx));
		(HostValues before, HostValues after) = CreateValues(new Random(1));
		processor.Run(after);

		using (Assert.Multiple())
		{
			await Assert.That(wrongModel.Compare(before, after, false, new HashSet<char>())).StartsWith("RAX");
			await Assert.That(wrongFlags.Compare(before, after, false, new HashSet<char>())).StartsWith("flag");
			await Assert.That(rightModel.Compare(before, after, false, new HashSet<char>())).IsNull();
		}
	}

	[Test]
	public async Task InstructionsWithoutSemanticsAreRefused()
	{
		(string Name, Action<Assembler> Assemble)[] samples =
		[
			("an atomic addition", c => c.@lock.add(__dword_ptr[rax], ecx)),
			("an exchange with memory", c => c.xchg(__[rax], rcx)),
			("a string instruction", c => c.movsd()),
			("a string comparison", c => c.cmpsd()),
			("an instruction on mm registers", c => c.movq(mm0, mm1)),
			("an AVX instruction", c => c.vaddss(xmm0, xmm1, xmm2)),
			("thread-local memory", c => c.mov(rax, __qword_ptr.fs[0x28])),
			("a 32-bit address", c => c.mov(eax, __dword_ptr[ecx])),
			("a population count", c => c.popcnt(eax, ecx)),
			("a bit outside its operand", c => c.bt(__dword_ptr[rax], ecx)),
			("a wide dividend", c => c.idiv(ecx)),
			("an approximation", c => c.rsqrtss(xmm0, xmm1)),
			("bytes in an unknown order", c => c.pshufb(xmm0, xmm1)),
			("a processor identification", c => c.cpuid()),
		];

		using (Assert.Multiple())
		{
			foreach ((string name, Action<Assembler> assemble) in samples)
			{
				await Assert.That(FindReason(assemble)).IsEqualTo(StubReason.UnsupportedInstruction).Because(name);
			}
		}
	}

	private static StubReason? FindReason(Action<Assembler> assemble)
	{
		try
		{
			_ = new InstructionModel(assemble);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private static string Sort(IEnumerable<char> flags)
	{
		return string.Concat(flags.Order());
	}

	/// <summary>
	/// Creates two copies of the same random values: one to keep and one to run.
	/// </summary>
	private static (HostValues, HostValues) CreateValues(Random random)
	{
		HostValues a = new();
		HostValues b = new();
		// Equal operands are an edge of every comparison.
		ulong shared = PickInteger(random);
		for (int i = 0; i < HostValues.RegisterCount; i++)
		{
			a.General[i] = random.Next(4) == 0 ? shared : PickInteger(random);
			a.Vectors[i] = random.Next(5) == 0 && i > 0 ? a.Vectors[i - 1] : PickVector(random);
		}
		for (int i = 0; i < HostProcessor.MemorySize; i += 16)
		{
			UInt128 value = random.Next(2) == 0 ? PickVector(random) : ((UInt128)PickInteger(random) << 64) | (random.Next(4) == 0 ? shared : PickInteger(random));
			BinaryPrimitives.WriteUInt128LittleEndian(a.Memory.AsSpan(i), value);
		}
		a.Flags = unchecked((ulong)random.NextInt64()) & AllFlags;
		a.General.CopyTo(b.General, 0);
		a.Vectors.CopyTo(b.Vectors, 0);
		a.Memory.CopyTo(b.Memory, 0);
		b.Flags = a.Flags;
		return (a, b);
	}

	private static ulong PickInteger(Random random)
	{
		return random.Next(3) == 0 ? unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)) : SpecialIntegers[random.Next(SpecialIntegers.Length)];
	}

	private static UInt128 PickVector(Random random)
	{
		return ((UInt128)PickLanes(random) << 64) | PickLanes(random);
	}

	/// <summary>
	/// A double, two floats or integers.
	/// </summary>
	private static ulong PickLanes(Random random)
	{
		return random.Next(5) switch
		{
			0 or 1 => BitConverter.DoubleToUInt64Bits(PickNumber(random)),
			2 or 3 => ((ulong)BitConverter.SingleToUInt32Bits((float)PickNumber(random)) << 32) | BitConverter.SingleToUInt32Bits((float)PickNumber(random)),
			_ => PickInteger(random),
		};
	}

	private static double PickNumber(Random random)
	{
		return random.Next(3) == 0 ? (random.NextDouble() - 0.5) * 1e6 : SpecialNumbers[random.Next(SpecialNumbers.Length)];
	}
}
