using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native.Arm64;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Arm64;

/// <summary>
/// The decoder for ARM64.
/// </summary>
internal class Arm64DecoderTests
{
	[Test]
	public async Task EveryFieldIsWhatLlvmSays()
	{
		List<string> problems = [.. Arm64Samples.Lines.Where(l => Arm64Text.Write(l.Code) != l.Text).Select(l => $"{l.Code.Word:x8} {l.Text}: {Arm64Text.Write(l.Code)}")];

		using (Assert.Multiple())
		{
			await Assert.That(problems).IsEmpty();
			await Assert.That(Arm64Samples.All.Count).IsGreaterThan(500);
		}
	}

	[Test]
	[Arguments(0x12000000u | (0x3Fu << 10), "a mask of nothing but ones")]
	[Arguments(0x12400000u, "a mask of 64 bits for 32")]
	[Arguments(0x32800000u, "movk without its first bit")]
	[Arguments(0x52C00000u, "movz to the upper half of 32 bits")]
	[Arguments(0x53008000u, "a bitfield outside of 32 bits")]
	[Arguments(0x0B008000u, "a shift by 32 of 32 bits")]
	[Arguments(0x0BC00000u, "an addition with a rotation")]
	[Arguments(0x0B201400u, "an extension that shifts by five")]
	[Arguments(0x1AC00000u, "a division without its last bits")]
	[Arguments(0x9B400000u, "smulh with an addend")]
	[Arguments(0xF8602800u, "an index of 16 bits")]
	[Arguments(0x69000000u, "a store of memory tags")]
	[Arguments(0x1EE00000u, "16-bit floating-point numbers")]
	[Arguments(0x1E604000u | (1u << 15) * 5, "a conversion from 64 to 64 bits")]
	[Arguments(0xD50320DFu, "a hint that changes the address to return to")]
	[Arguments(0xD503335Fu, "clrex")]
	[Arguments(0x4E284800u, "encryption")]
	[Arguments(0x4E030085u, "a table of bytes")]
	[Arguments(0x04200000u, "scalable vectors")]
	[Arguments(0xD65F0BFFu, "retaa")]
	public async Task WordsOutsideOfTheTablesAreUnknown(uint word, string reason)
	{
		await Assert.That(Arm64Code.Decode(0, word).Operation).IsEqualTo(Arm64Operation.Unknown).Because(reason);
	}

	[Test]
	public async Task JumpsKnowWhereTheyGo()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Read(0x17FFFFFF)).IsEqualTo((FlowControl.UnconditionalBranch, 0xFFCul)).Because("b -4");
			await Assert.That(Read(0x94000002)).IsEqualTo((FlowControl.Call, 0x1008ul)).Because("bl +8");
			await Assert.That(Read(0x54FFFFE1)).IsEqualTo((FlowControl.ConditionalBranch, 0xFFCul)).Because("b.ne -4");
			await Assert.That(Read(0xB4000040)).IsEqualTo((FlowControl.ConditionalBranch, 0x1008ul)).Because("cbz x0, +8");
			await Assert.That(Read(0x3707FFE0)).IsEqualTo((FlowControl.ConditionalBranch, 0xFFCul)).Because("tbnz w0, #0, -4");
			await Assert.That(Read(0xD61F0220)).IsEqualTo((FlowControl.IndirectBranch, 0ul)).Because("br x17");
			await Assert.That(Read(0xD63F0100)).IsEqualTo((FlowControl.IndirectCall, 0ul)).Because("blr x8");
			await Assert.That(Read(0xD4200020)).IsEqualTo((FlowControl.Exception, 0ul)).Because("brk #1");
		}

		static (FlowControl, ulong) Read(uint word)
		{
			Arm64Instruction instruction = new(Arm64Code.Decode(0x1000, word));
			return (instruction.FlowControl, instruction.NearBranchTarget);
		}
	}

	[Test]
	public async Task OnlyAReturnToTheCallerIsPlain()
	{
		using (Assert.Multiple())
		{
			await Assert.That(new Arm64Instruction(Arm64Code.Decode(0, 0xD65F03C0)).IsPlainReturn).IsTrue().Because("ret");
			await Assert.That(new Arm64Instruction(Arm64Code.Decode(0, 0xD65F0000)).IsPlainReturn).IsFalse().Because("ret x0");
		}
	}

	[Test]
	public async Task RegistersThatChangeAreKnown()
	{
		using (Assert.Multiple())
		{
			await Assert.That(GetWritten(0xA8C17BFD)).IsEqualTo("X29 X30 SP").Because("ldp x29, x30, [sp], #16");
			await Assert.That(GetWritten(0xF81F0FFE)).IsEqualTo("SP").Because("str x30, [sp, #-16]!");
			await Assert.That(GetWritten(0xBD402C20)).IsEqualTo("V0").Because("ldr s0, [x1, #44]");
			await Assert.That(GetWritten(0xEB01001F)).IsEqualTo("").Because("subs xzr, x0, x1");
			await Assert.That(GetWritten(0x1E260000)).IsEqualTo("X0").Because("fmov w0, s0");
			await Assert.That(GetWritten(0x94000002)).IsEqualTo("X30").Because("bl");
			await Assert.That(GetWritten(0x885FFC20)).IsEqualTo("X0").Because("ldaxr w0, [x1]");
			await Assert.That(GetWritten(0x880FFC31)).IsEqualTo("X15").Because("stlxr w15, w17, [x1]");
		}

		static string GetWritten(uint word)
		{
			Arm64Instruction instruction = new(Arm64Code.Decode(0, word));
			return string.Join(' ', RegisterFile.Arm64.All.Where(instruction.Writes).OrderBy(r => r.IsVector).ThenBy(r => r.Index).Select(RegisterFile.Arm64.GetName));
		}
	}

	[Test]
	public async Task InstructionsStartAtMultiplesOfFour()
	{
		InstructionReader reader = InstructionReader.Create(NativeProcessor.Arm64, [0x00, 0x00, 0x80, 0x52, 0xC0, 0x03, 0x5F, 0xD6], 0x1000);

		using (Assert.Multiple())
		{
			await Assert.That(reader.Read(0x1004)?.IsPlainReturn).IsTrue();
			await Assert.That(reader.Read(0x1002)).IsNull();
			await Assert.That(reader.Read(0x1008)).IsNull();
		}
	}
}
