namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Checks what happens at the border between two methods.
/// </summary>
internal class CallingConventionTests
{
	/// <summary>
	/// A method with a large result has the place for it in front of the object, for example <c>get_Current</c> of a list of vectors.
	/// </summary>
	[Test]
	[Arguments(false, 0x1010ul, 0x2000ul)]
	[Arguments(true, 0x1000ul, 0x2010ul)]
	public async Task ObjectOfAVirtualCallIsBehindThePlaceOfTheResult(bool hasResultPlace, ulong first, ulong second)
	{
		EmulatedProcessor processor = new(new EmulatedMemory());
		processor.Registers[EmulatedProcessor.Rcx] = 0x1000;
		processor.Registers[EmulatedProcessor.Rdx] = 0x2000;
		CallingConvention.Unbox(processor, hasResultPlace);
		using (Assert.Multiple())
		{
			await Assert.That(processor.Registers[EmulatedProcessor.Rcx]).IsEqualTo(first);
			await Assert.That(processor.Registers[EmulatedProcessor.Rdx]).IsEqualTo(second);
		}
	}

	/// <summary>
	/// <c>throw</c> with null ends the program in a game, so it has to be the same for the machine code and the IL.
	/// </summary>
	[Test]
	public async Task ThrowingNullIsACrash()
	{
		using (Assert.Multiple())
		{
			await Assert.That(ManagedException.Create(0)).IsTypeOf<BadAddressException>();
			await Assert.That(ManagedException.Create(0x1000)).IsTypeOf<ManagedException>();
		}
	}

	/// <summary>
	/// Calls fail in some runs, so that handlers run, and never in every third one, so that the code behind the calls runs too.
	/// </summary>
	[Test]
	public async Task SomeCallsFail()
	{
		string?[] failures = [.. Enumerable.Range(0, 12).SelectMany(seed => Enumerable.Range(0, 20).Select(call => EngineBorder.FindFailure(seed, call)))];
		using (Assert.Multiple())
		{
			await Assert.That(failures.Where((_, i) => i / 20 % 3 == 0)).IsEquivalentTo(new string?[80]);
			await Assert.That(failures.Count(f => f is not null)).IsBetween(16, 60);
			await Assert.That(failures.Distinct().Count()).IsGreaterThan(3);
		}
	}
}
