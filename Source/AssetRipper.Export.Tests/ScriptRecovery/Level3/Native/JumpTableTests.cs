using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Jumps through a table of addresses, as compilers write them for a <c>switch</c>. Each case returns a number of its own.
/// </summary>
internal class JumpTableTests
{
	private const int CaseCount = 5;
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	/// <summary>
	/// Clang stores the distances from the table itself.
	/// </summary>
	[Test]
	public async Task TableOfDistancesFromItself()
	{
		LiftedMethod lifted = Lift((c, table, otherwise) =>
		{
			c.cmp(ecx, CaseCount - 1);
			c.ja(otherwise);
			c.mov(eax, ecx);
			c.lea(rdx, __[table]);
			c.movsxd(rax, __dword_ptr[rdx + rax * 4]);
			c.add(rax, rdx);
			c.jmp(rax);
		}, (target, table) => unchecked(target - table));

		await ExpectCases(lifted, 0);
	}

	/// <summary>
	/// MSVC stores the distances from the start of the binary. The numbers start with -3 here.
	/// </summary>
	[Test]
	public async Task TableOfDistancesFromTheBinary()
	{
		LiftedMethod lifted = Lift((c, table, otherwise) =>
		{
			c.add(ecx, 3);
			c.cmp(ecx, CaseCount - 1);
			c.ja(otherwise);
			c.movsxd(rax, ecx);
			c.lea(rdx, __[table]);
			c.mov(ecx, __dword_ptr[rdx + rax * 4]);
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rdx, LifterHarness.Global(harness.Binary.BaseAddress)));
			c.add(rcx, rdx);
			c.jmp(rcx);
		}, (target, _) => target - harness.Binary.BaseAddress);

		await ExpectCases(lifted, 3);
	}

	[Test]
	public async Task JumpThatIsNoSwitchIsRefused()
	{
		using (Assert.Multiple())
		{
			await Refuse("nothing says how many numbers there are", (c, table, otherwise) => Jump(c, table));
			await Refuse("another number is compared", (c, table, otherwise) =>
			{
				c.cmp(r8d, CaseCount - 1);
				c.ja(otherwise);
				Jump(c, table);
			});
			await Refuse("negative numbers arrive, too", (c, table, otherwise) =>
			{
				c.cmp(ecx, CaseCount - 1);
				c.jg(otherwise);
				Jump(c, table);
			});
			await Refuse("a number behind the table arrives", (c, table, otherwise) =>
			{
				c.cmp(ecx, CaseCount);
				c.ja(otherwise);
				Jump(c, table);
			});
			await Refuse("the number is changed after the comparison", (c, table, otherwise) =>
			{
				c.cmp(ecx, CaseCount - 1);
				c.ja(otherwise);
				c.imul(ecx, ecx, 3);
				Jump(c, table);
			});
			await Refuse("a target is not in the method", (c, table, otherwise) =>
			{
				c.cmp(ecx, CaseCount - 1);
				c.ja(otherwise);
				Jump(c, table);
			}, (target, table) => unchecked(target - table + 0x10000));
			await Refuse("the table can change", (c, table, otherwise) =>
			{
				c.cmp(ecx, CaseCount - 1);
				c.ja(otherwise);
				Jump(c, table);
			}, isReadable: false);
		}
	}

	private static void Jump(Assembler c, Label table)
	{
		c.mov(eax, ecx);
		c.lea(rdx, __[table]);
		c.movsxd(rax, __dword_ptr[rdx + rax * 4]);
		c.add(rax, rdx);
		c.jmp(rax);
	}

	private async Task ExpectCases(LiftedMethod lifted, int distance)
	{
		TermFactory terms = harness.Terms;
		Term value = terms.Argument(0, harness.Game.Int32);
		BlockExit exit = lifted.Blocks[0].Exit;
		Term?[] results = [.. exit.Edges.Select(e => lifted.Blocks[e.Target].Exit.Value)];

		using (Assert.Multiple())
		{
			await Assert.That(exit.Kind).IsEqualTo(BlockExitKind.Switch);
			await Assert.That(exit.Value).IsEqualTo(terms.Add(value, terms.Constant((uint)distance, 32)));
			await Assert.That(results).IsEquivalentTo([.. Enumerable.Range(0, CaseCount).Select(i => terms.Constant((uint)(i * 100 + 7), 32)), terms.Constant(99, 32)]);
			await Assert.That(lifted.Blocks[0].Effects).IsEmpty();
		}
	}

	private async Task Refuse(string mistake, Action<Assembler, Label, Label> assemble, Func<ulong, ulong, ulong>? getEntry = null, bool isReadable = true)
	{
		StubReason? reason = null;
		try
		{
			Lift(assemble, getEntry ?? ((target, table) => unchecked(target - table)), isReadable);
		}
		catch (StubException exception)
		{
			reason = exception.Reason;
		}
		await Assert.That(reason).IsEqualTo(StubReason.JumpTable).Because(mistake);
	}

	/// <summary>
	/// Lifts a method with a table behind its code.
	/// </summary>
	/// <param name="assemble">Writes the jump, given the table and where all other numbers go.</param>
	/// <param name="getEntry">The entry for a target, given the addresses of the target and the table.</param>
	/// <param name="isReadable">Whether the table certainly never changes.</param>
	private LiftedMethod Lift(Action<Assembler, Label, Label> assemble, Func<ulong, ulong, ulong> getEntry, bool isReadable = true)
	{
		ManagedMethod method = harness.AddStaticMethod($"Switch{harness.Game.Unit.Definition!.Methods.Count}", harness.Game.Int32, harness.Game.Int32, harness.Game.Int32, harness.Game.Int32);
		uint[] entries = new uint[CaseCount];
		// The entries depend on where the targets are, so the code is written twice.
		Assembler first = new(64);
		(Label table, Label[] targets) = Write(first);
		using MemoryStream stream = new();
		AssemblerResult result = first.Assemble(new StreamCodeWriter(stream), LifterHarness.Start, BlockEncoderOptions.ReturnNewInstructionOffsets);
		entries = [.. targets.Select(t => unchecked((uint)getEntry(result.GetLabelRIP(t), result.GetLabelRIP(table))))];
		return harness.Lift(method, c => Write(c), isReadable);

		(Label Table, Label[] Targets) Write(Assembler c)
		{
			Label numbers = c.CreateLabel();
			Label otherwise = c.CreateLabel();
			Label[] cases = [.. Enumerable.Range(0, CaseCount).Select(_ => c.CreateLabel())];
			assemble(c, numbers, otherwise);
			for (int i = 0; i < CaseCount; i++)
			{
				c.Label(ref cases[i]);
				c.mov(eax, i * 100 + 7);
				c.ret();
			}
			c.Label(ref otherwise);
			c.mov(eax, 99);
			c.ret();
			c.Label(ref numbers);
			foreach (uint entry in entries)
			{
				c.dd(entry);
			}
			return (numbers, cases);
		}
	}
}
