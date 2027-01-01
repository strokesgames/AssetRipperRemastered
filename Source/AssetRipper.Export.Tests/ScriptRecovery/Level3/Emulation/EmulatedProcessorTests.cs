using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks the emulated processor against the real one of this computer.
/// </summary>
internal class EmulatedProcessorTests
{
	private const int Runs = 25;
	private const int MinimumEncodings = 600;

	/// <summary>
	/// Every encoding that the emulated processor knows has the same effect on the registers, the flags and the memory as on a real one.
	/// </summary>
	[Test]
	[NotInParallel(nameof(RealProcessor))]
	public async Task EveryInstructionDoesWhatTheRealProcessorDoes()
	{
		Skip.Unless(RealProcessor.IsSupported, "Needs an x86-64 processor.");
		List<string> differences = [];
		int encodings = 0;
		using (InstructionSamples samples = new(1))
		{
			foreach (Code code in InstructionSamples.Encodings)
			{
				encodings++;
				if (samples.Compare(code, Runs, out _) is { } difference)
				{
					differences.Add(difference);
				}
			}
		}
		using (Assert.Multiple())
		{
			await Assert.That(differences).IsEmpty();
			await Assert.That(encodings).IsGreaterThan(MinimumEncodings);
		}
	}

	/// <summary>
	/// An instruction can leave a flag without a meaning. Code that uses it could do anything, so the run ends.
	/// </summary>
	[Test]
	public async Task FlagWithoutAMeaningEndsTheRun()
	{
		EmulatedProcessor processor = new(new EmulatedMemory());
		processor.SetFlags(ProcessorFlags.All, ProcessorFlags.Zero, ProcessorFlags.Adjust | ProcessorFlags.Sign);
		await Assert.That(processor.Has(ProcessorFlags.Zero)).IsTrue();
		await Assert.That(() => processor.Has(ProcessorFlags.Sign)).Throws<NotPossibleException>();
	}

	/// <summary>
	/// An instruction that the emulated processor does not know ends the run with its name.
	/// </summary>
	[Test]
	public async Task UnknownInstructionEndsTheRun()
	{
		// cpuid
		MachineInstruction instruction = new(Decoder.Create(64, new ByteArrayCodeReader([0x0F, 0xA2])).Decode());
		EmulatedProcessor processor = new(new EmulatedMemory());
		NotPossibleException? exception = null;
		try
		{
			instruction.Execute.Invoke(processor, instruction);
		}
		catch (NotPossibleException thrown)
		{
			exception = thrown;
		}
		await Assert.That(exception?.Reason).IsEqualTo("instruction Cpuid");
	}
}
