using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// A copy of a function of the runtime counts as a call only if nothing in it is different.
/// </summary>
internal class X86InternalCallTests
{
	[Test]
	public async Task ACopyBecomesACall()
	{
		MethodCode code = new SyntheticInternalCall().CreateReader().Read(SyntheticInternalCall.Caller);
		string[] text = Decode(code);

		using (Assert.Multiple())
		{
			await Assert.That(code.Handlers).IsNull().Because("the cleanup happens in the function");
			await Assert.That(text.Take(8).SequenceEqual(
			[
				"push rdi",
				"sub rsp,20h",
				"mov rdi,rcx",
				"cmp qword ptr [rdi+10h],0",
				"jne short 000000018000113Dh",
				"mov rcx,rdi",
				"call 0000000180001000h",
				"mov [rsp+38h],rax",
			])).IsTrue().Because(string.Join(" ; ", text));
			await Assert.That(text.Skip(8).SkipWhile(t => t == "nop").SequenceEqual(["mov rax,[rdi+10h]", "add rsp,20h", "pop rdi", "ret"])).IsTrue().Because(string.Join(" ; ", text));
		}
	}

	[Test]
	[Arguments("size")]
	[Arguments("callee")]
	[Arguments("field")]
	[Arguments("value")]
	[Arguments("register")]
	[Arguments("another instruction")]
	[Arguments("jump into the copy")]
	[Arguments("cleanup")]
	[Arguments("variable of the cleanup")]
	public async Task AnythingElseIsNoCopy(string difference)
	{
		await Assert.That(FindReason(new SyntheticInternalCall(difference).CreateReader(), SyntheticInternalCall.Caller)).IsEqualTo(StubReason.ExceptionHandler);
	}

	/// <summary>
	/// The function itself must not turn into one that calls itself forever.
	/// </summary>
	[Test]
	public async Task TheFunctionIsNoCopyOfItself()
	{
		SyntheticInternalCall binary = new();

		using (Assert.Multiple())
		{
			await Assert.That(binary.ReadFunction()).IsNotNull();
			await Assert.That(FindReason(binary.CreateReader(), SyntheticInternalCall.Function)).IsEqualTo(StubReason.ExceptionHandler);
			await Assert.That(FindReason(binary.CreateReader(false), SyntheticInternalCall.Caller)).IsEqualTo(StubReason.ExceptionHandler).Because("nobody knows the function");
		}
	}

	private static string[] Decode(MethodCode code)
	{
		ImmutableArray<byte> bytes = code.Bytes.Single();
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader([.. bytes]), code.Address);
		List<string> result = [];
		while (decoder.IP < code.Ranges[0].End)
		{
			result.Add(decoder.Decode().ToString());
		}
		return [.. result];
	}

	private static StubReason? FindReason(MethodCodeReader reader, ulong address)
	{
		try
		{
			// A function that keeps its handlers is not refused, but it does not know where the exceptions of the copy go.
			MethodCode code = reader.Read(address);
			return code.Handlers is null ? null : StubReason.ExceptionHandler;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}
}
