using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// A function without unwind information counts as one without a handler, so its code has to be possible without the information.
/// </summary>
internal class LeafFunctionsTests
{
	private const ulong CodeAddress = 0x180001800;
	private const ulong OtherFunction = 0x180002000;

	/// <summary>
	/// What compilers write into functions that need unwind information.
	/// </summary>
	public static IEnumerable<Func<(string Name, Action<Assembler> Code)>> GetImpossibleCode()
	{
		yield return () => ("a stack frame", c => c.sub(rsp, 0x28));
		yield return () => ("a call", c => c.call(OtherFunction));
		yield return () => ("an indirect call", c => c.call(rax));
		yield return () => ("a saved register", c => c.push(rbx));
		yield return () => ("a restored register", c => c.pop(rbx));
		yield return () => ("an aligned stack", c => c.and(rsp, -16));
		yield return () => ("a large stack frame", c => c.lea(rsp, __[rsp - 0x1000]));
		yield return () => ("a restored stack pointer", c => c.mov(rsp, r11));
		yield return () => ("an exchanged stack pointer", c => c.xchg(rax, rsp));
	}

	/// <summary>
	/// The space for the four register arguments belongs to the function even if it is a leaf.
	/// </summary>
	public static IEnumerable<Func<(string Name, Action<Assembler> Code)>> GetPossibleCode()
	{
		yield return () => ("a stored argument", c => c.mov(__dword_ptr[rsp + 8], ecx));
		yield return () => ("an argument on the stack", c => c.mov(eax, __dword_ptr[rsp + 0x28]));
		yield return () => ("the stack pointer as a value", c => c.lea(rax, __[rsp + 8]));
		yield return () => ("a jump to another function", c => c.jmp(OtherFunction));
	}

	[Test]
	[MethodDataSource(nameof(GetImpossibleCode))]
	public async Task CodeThatNeedsTheInformationIsNoLeaf(string name, Action<Assembler> code)
	{
		using (Assert.Multiple())
		{
			await Assert.That(FindReason(code, false)).IsEqualTo(StubReason.UnknownUnwindInformation).Because(name);
			await Assert.That(FindReason(code, true)).IsNull().Because("with the information, all of this is allowed");
		}
	}

	[Test]
	[MethodDataSource(nameof(GetPossibleCode))]
	public async Task OtherCodeCanBeALeaf(string name, Action<Assembler> code)
	{
		await Assert.That(FindReason(code, false)).IsNull().Because(name);
	}

	/// <summary>
	/// Only the code that is reached counts. What lies behind a leaf function belongs to something else.
	/// </summary>
	[Test]
	public async Task CodeBehindTheEndDoesNotCount()
	{
		await Assert.That(FindReason(c =>
		{
			c.ret();
			c.push(rbx);
			c.sub(rsp, 0x20);
		}, false)).IsNull();
	}

	private static StubReason? FindReason(Action<Assembler> assemble, bool isExact)
	{
		Assembler assembler = new(64);
		assemble(assembler);
		assembler.ret();
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), CodeAddress);
		MethodCode code = new(CodeAddress, [new CodeRange(CodeAddress, (uint)stream.Length)], [[.. stream.ToArray()]], isExact);
		try
		{
			_ = new ControlFlowGraph(code, EngineLimits.Default, a => a == OtherFunction, _ => false);
			return null;
		}
		catch (StubException exception)
		{
			return exception.Reason;
		}
	}
}
