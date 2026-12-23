using AssetRipper.Export.Tests.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// A function that returns a constant has the same code as many others, so its name must not come from anywhere.
/// </summary>
internal class ConstantFunctionsTests
{
	private const ulong CodeAddress = 0x180001800;

	private readonly EmissionFixture fixture = new();

	private SampleGame Game => fixture.Game;

	/// <summary>
	/// Code that depends on something, or that does something.
	/// </summary>
	public static IEnumerable<Func<(string Name, Action<Assembler> Code)>> GetOtherCode()
	{
		yield return () => ("an argument", c => c.mov(eax, edx));
		yield return () => ("a calculation", c => c.lea(eax, __[rdx + 1]));
		yield return () => ("a field", c => c.mov(eax, __dword_ptr[rcx + 0x10]));
		yield return () => ("no value at all", c => c.nop());
		yield return () => ("a store", c =>
		{
			c.xor(eax, eax);
			c.mov(__dword_ptr[rcx + 0x10], eax);
		});
		yield return () => ("a jump", c => c.jmp(CodeAddress + 0x100));
		yield return () => ("a call", c => c.call(CodeAddress + 0x100));
	}

	[Test]
	public async Task AFixedResultIsAConstant()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsConstant(Game.Int32, c => c.xor(eax, eax))).IsTrue();
			await Assert.That(IsConstant(Game.Int32, c => c.mov(eax, 5))).IsTrue();
			await Assert.That(IsConstant(Game.Boolean, c => c.mov(al, 1))).IsTrue();
			await Assert.That(IsConstant(Game.Single, c => c.xorps(xmm0, xmm0))).IsTrue();
			await Assert.That(IsConstant(null, c => { })).IsTrue().Because("a method without a result can be empty");
		}
	}

	[Test]
	[MethodDataSource(nameof(GetOtherCode))]
	public async Task OtherCodeIsNoConstant(string name, Action<Assembler> code)
	{
		await Assert.That(IsConstant(Game.Int32, code)).IsFalse().Because(name);
	}

	[Test]
	public async Task AMethodWithoutCodeIsNoConstant()
	{
		ConstantFunctions constants = new(new FixedMethods(), new FixedCode([]), new SampleCallingConvention(NativePlatform.Windows), new SampleTypeLayout(Game.Model), EngineLimits.Default);

		await Assert.That(constants.IsConstant(Game.FindMethod("Unit", "GetHealth"))).IsFalse();
	}

	private bool IsConstant(ManagedType? returnType, Action<Assembler> assemble)
	{
		ManagedMethod method = fixture.AddMethod("Get", returnType, Game.Int32);
		Assembler assembler = new(64);
		assemble(assembler);
		assembler.ret();
		using MemoryStream stream = new();
		assembler.Assemble(new StreamCodeWriter(stream), CodeAddress);
		FixedMethods methods = new();
		methods.Add(CodeAddress, method);
		ConstantFunctions constants = new(methods, new FixedCode([.. stream.ToArray()]), new SampleCallingConvention(NativePlatform.Windows), new SampleTypeLayout(Game.Model), EngineLimits.Default);
		return constants.IsConstant(method);
	}

	private sealed class FixedCode : IMethodCodeReader
	{
		private readonly ImmutableArray<byte> bytes;

		public FixedCode(ImmutableArray<byte> bytes)
		{
			this.bytes = bytes;
		}

		public MethodCode Read(ulong address)
		{
			return new MethodCode(address, [new CodeRange(address, (uint)bytes.Length)], [bytes], true);
		}
	}
}
