using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Layout;

/// <summary>
/// The registers without regard to a processor.
/// </summary>
internal class NativeRegisterTests
{
	[Test]
	public async Task WholeRegistersOfX64HaveTheirNumbers()
	{
		using (Assert.Multiple())
		{
			await Assert.That((NativeRegister)Register.RAX).IsEqualTo(NativeRegister.General(0));
			await Assert.That((NativeRegister)Register.R15).IsEqualTo(NativeRegister.General(15));
			await Assert.That((NativeRegister)Register.XMM15).IsEqualTo(NativeRegister.Vector(15));
			await Assert.That(((NativeRegister)Register.None).Kind).IsEqualTo(NativeRegisterKind.None);
			await Assert.That(RegisterFile.X64.GetName(Register.RSP)).IsEqualTo("RSP");
			await Assert.That(RegisterFile.X64.GetName(Register.XMM7)).IsEqualTo("XMM7");
		}
	}

	[Test]
	[Arguments(Register.EAX)]
	[Arguments(Register.AH)]
	[Arguments(Register.YMM0)]
	[Arguments(Register.XMM16)]
	public async Task PartsOfRegistersAreNoRegisters(Register register)
	{
		await Assert.That(() => (NativeRegister)register).Throws<ArgumentOutOfRangeException>();
	}

	[Test]
	public async Task EveryRegisterHasItsOwnUndefinedValue()
	{
		TermFactory terms = new(EngineLimits.Default);
		NativeState state = new(terms, new StackFrame(8));

		using (Assert.Multiple())
		{
			await Assert.That(state.Registers.All.Length).IsEqualTo(32);
			await Assert.That(state.Registers.All.Select(state.Read).Distinct().Count()).IsEqualTo(32);
			await Assert.That(state.Read(state.Registers.StackPointer)).IsSameReferenceAs(terms.StackPointer());
		}
	}
}
