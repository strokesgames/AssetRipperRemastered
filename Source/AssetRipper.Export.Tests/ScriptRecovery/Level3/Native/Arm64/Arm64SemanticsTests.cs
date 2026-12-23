using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// Compares the meaning of ARM64 instructions with the reference that follows the manual, for random inputs.
/// </summary>
/// <remarks>
/// The environment variable <c>ASSETRIPPER_INSTRUCTION_ROUNDS</c> sets the number of inputs per sample for a longer run.
/// </remarks>
internal class Arm64SemanticsTests
{
	private const int DefaultRounds = 60;
	private static readonly ulong[] SpecialIntegers =
	[
		0, 1, 2, 3, 7, 8, 0x1F, 0x20, 0x3F, 0x40, 0x7F, 0x80, 0xFF, 0x100, 0x7FFF, 0x8000, 0xFFFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFF80, 0xFFFFFFFE, 0xFFFFFFFF,
		0x100000000, 0x7FFFFFFFFFFFFFFF, 0x8000000000000000, 0xFFFFFFFF00000000, 0xFFFFFFFFFFFFFF80, 0xFFFFFFFFFFFFFFFE, ulong.MaxValue,
	];
	private static readonly double[] SpecialNumbers =
	[
		0, -0.0, 1, -1, 0.5, -1.5, 2.5, 1e-45, 1e10, -1e10, 1e30, 1e300, 2147483647, 2147483648, -2147483649, 9.2233720368547758E+18, float.MaxValue,
		double.PositiveInfinity, double.NegativeInfinity, double.NaN, 0.1,
	];

	/// <summary>
	/// Instructions that are understood in general, but not with operands of which nothing is known.
	/// </summary>
	private static readonly HashSet<Arm64Operation> DependentOperations = [Arm64Operation.FloatMinimum, Arm64Operation.FloatMaximum, Arm64Operation.FloatMinimumNumber, Arm64Operation.FloatMaximumNumber];

	/// <summary>
	/// Operations without a meaning of their own, or only for whoever knows more than the state.
	/// </summary>
	private static readonly HashSet<Arm64Operation> OtherOperations =
	[
		Arm64Operation.Trap, Arm64Operation.SystemCall, Arm64Operation.Barrier, Arm64Operation.LoadAcquire, Arm64Operation.StoreRelease, Arm64Operation.LoadExclusive, Arm64Operation.StoreExclusive,
		Arm64Operation.Atomic, Arm64Operation.CountLeadingZeros, Arm64Operation.CountLeadingSigns, Arm64Operation.FloatMultiplyAdd, Arm64Operation.FloatFromFixed, Arm64Operation.FloatToFixed,
	];

	public static IEnumerable<Arm64Operation> GetOperations()
	{
		return Arm64Samples.All.Select(s => s.Operation).Distinct().Where(o => !OtherOperations.Contains(o) && !DependentOperations.Contains(o) && !IsJump(o));
	}

	[Test]
	[MethodDataSource(nameof(GetOperations))]
	public async Task TheMeaningIsThatOfTheManual(Arm64Operation operation)
	{
		int rounds = int.TryParse(Environment.GetEnvironmentVariable("ASSETRIPPER_INSTRUCTION_ROUNDS"), out int value) ? value : DefaultRounds;
		List<string> problems = [];
		foreach (Arm64Code code in Arm64Samples.All.Where(s => s.Operation == operation && !IsRefused(s)))
		{
			if (FindProblem(code, rounds) is { } problem)
			{
				problems.Add($"{Arm64Text.Write(code)}: {problem}");
			}
		}

		await Assert.That(problems).IsEmpty();
	}

	[Test]
	public async Task AWrongMeaningIsNoticed()
	{
		// add w0, w1, w2 and sub w0, w1, w2
		Arm64Code addition = Arm64Code.Decode(0, 0x0B020020);
		Arm64Code subtraction = Arm64Code.Decode(0, 0x4B020020);
		Random random = new(1);
		Arm64Processor before = CreateValues(random);
		Arm64Processor after = before.Clone();
		after.Execute(addition.Word, 0);

		using (Assert.Multiple())
		{
			await Assert.That(new Arm64Model(addition).Compare(before, after)).IsNull();
			await Assert.That(new Arm64Model(subtraction).Compare(before, after)).StartsWith("x0");
		}
	}

	[Test]
	public async Task InstructionsWithoutSemanticsAreRefused()
	{
		using (Assert.Multiple())
		{
			foreach (Arm64Code code in Arm64Samples.All.Where(IsRefused))
			{
				await Assert.That(FindReason(code)).IsEqualTo(StubReason.UnsupportedInstruction).Because(Arm64Text.Write(code) ?? code.Name);
			}
			// fcvtas and tbl
			await Assert.That(FindReason(Arm64Code.Decode(0, 0x1E240008))).IsEqualTo(StubReason.UnsupportedInstruction);
			await Assert.That(FindReason(Arm64Code.Decode(0, 0x4E030085))).IsEqualTo(StubReason.UnsupportedInstruction);
		}
	}

	[Test]
	// fmin s0, s0, s1 | fmax | fminnm | fmaxnm, and the same with the operands in the other order
	[Arguments(0x1E215800u, 5)]
	[Arguments(0x1E214800u, 4)]
	[Arguments(0x1E217800u, 7)]
	[Arguments(0x1E216800u, 6)]
	[Arguments(0x1E205820u, 5)]
	[Arguments(0x1E204820u, 4)]
	[Arguments(0x1E207820u, 7)]
	[Arguments(0x1E206820u, 6)]
	public async Task ExtremesWithAConstantAreOneComparison(uint word, int operation)
	{
		using (Assert.Multiple())
		{
			await Assert.That(SpecialNumbers.Count(n => n == 0)).IsEqualTo(2).Because("there are two zeros");
			// fmov s1, #1.0 | movi d1, #0 | movi v1.2s, #128, lsl #24
			foreach ((uint load, float constant) in ((uint, float)[])[(0x1E2E1001, 1), (0x2F00E401, 0), (0x0F046401, -0.0f)])
			{
				foreach (double number in SpecialNumbers)
				{
					float input = (float)number;
					float expected = (float)Arm64Processor.Compute(operation, input, constant, 32);
					float result = RunWithConstant(load, word, input);
					await Assert.That(BitConverter.SingleToUInt32Bits(result) == BitConverter.SingleToUInt32Bits(expected) || (float.IsNaN(result) && float.IsNaN(expected))).IsTrue()
						.Because($"{input} and {constant} give {result} instead of {expected}");
				}
			}
		}
	}

	private static float RunWithConstant(uint load, uint word, float input)
	{
		Arm64Model model = new(Arm64Code.Decode(0, load));
		return model.Continue(Arm64Code.Decode(4, word), BitConverter.SingleToUInt32Bits(input));
	}

	private static string? FindProblem(in Arm64Code code, int rounds)
	{
		Arm64Model model;
		try
		{
			model = new Arm64Model(code);
		}
		catch (StubException exception)
		{
			return $"{exception.Reason} {exception.Detail}";
		}
		Random random = new((int)(code.Word & 0xFFFF));
		for (int i = 0; i < rounds; i++)
		{
			Arm64Processor before = CreateValues(random);
			Arm64Processor after = before.Clone();
			if (!after.Execute(code.Word, code.Address))
			{
				return "the reference does not know it";
			}
			if (model.Compare(before, after) is { } problem)
			{
				return problem;
			}
		}
		return null;
	}

	private static StubReason? FindReason(in Arm64Code code)
	{
		try
		{
			_ = new Arm64Model(code);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}

	private static bool IsRefused(Arm64Code code)
	{
		// There is no conversion to a number without a sign, for which IL2CPP does not use one instruction alone.
		return OtherOperations.Contains(code.Operation) || DependentOperations.Contains(code.Operation) || (code.Operation is Arm64Operation.FloatToInteger && code.Has(16));
	}

	private static bool IsJump(Arm64Operation operation)
	{
		return operation is >= Arm64Operation.Jump and <= Arm64Operation.Return;
	}

	private static Arm64Processor CreateValues(Random random)
	{
		Arm64Processor values = new() { Seed = random.Next(), N = random.Next(2) == 0, Z = random.Next(2) == 0, C = random.Next(2) == 0, O = random.Next(2) == 0 };
		// Equal operands are an edge of every comparison.
		ulong shared = PickInteger(random);
		for (int i = 0; i < 32; i++)
		{
			values.X[i] = random.Next(4) == 0 ? shared : PickInteger(random);
			values.V[i] = random.Next(5) == 0 && i > 0 ? values.V[i - 1] : ((UInt128)PickLanes(random) << 64) | PickLanes(random);
		}
		return values;
	}

	private static ulong PickInteger(Random random)
	{
		return random.Next(3) == 0 ? unchecked((ulong)random.NextInt64(long.MinValue, long.MaxValue)) : SpecialIntegers[random.Next(SpecialIntegers.Length)];
	}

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
