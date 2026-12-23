using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using Iced.Intel;
using System.Collections.Immutable;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// A <c>try</c> block around a call disappears if the compiler believes that the called method never throws.
/// </summary>
internal class SilentDivisionTests
{
	private const uint First = 0x1000;
	private const uint Second = 0x1040;
	private const uint Third = 0x1080;
	private const uint FunctionSize = 0x40;
	private const ulong ThrowHelper = SyntheticUnwindInformation.ImageBase + 0x7000;

	[Test]
	public async Task OnlyADivisionThatCanFailIsSilent()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsSilent(c => c.idiv(r8d))).IsTrue();
			await Assert.That(IsSilent(c => c.div(__dword_ptr[rcx]))).IsTrue();
			await Assert.That(IsSilent(c => c.add(eax, 5))).IsFalse();
			await Assert.That(IsSilent(c =>
			{
				c.mov(r8d, 10);
				c.cdq();
				c.idiv(r8d);
			})).IsFalse();
			await Assert.That(IsSilent(c =>
			{
				c.push(10);
				c.pop(r8);
				c.cdq();
				c.idiv(r8d);
			})).IsFalse();
			await Assert.That(IsSilent(c =>
			{
				c.mov(r8d, -1);
				c.idiv(r8d);
			})).IsTrue().Because("the smallest number divided by -1 fails too");
			await Assert.That(IsSilent(c =>
			{
				Label divide = c.CreateLabel();
				c.mov(r8d, edx);
				c.test(ecx, ecx);
				c.je(divide);
				c.mov(r8d, 10);
				c.Label(ref divide);
				c.idiv(r8d);
			})).IsTrue().Because("the divisor is only constant on one way");
		}
	}

	[Test]
	public async Task AMethodThatThrowsAnywayIsNotSilent()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsSilent(c =>
			{
				Label fail = c.CreateLabel();
				c.test(rcx, rcx);
				c.je(fail);
				c.idiv(r8d);
				c.ret();
				c.Label(ref fail);
				c.call(ThrowHelper);
			})).IsFalse();
			await Assert.That(IsSilent(c =>
			{
				c.idiv(r8d);
				c.call(rdx);
			})).IsFalse().Because("the compiler does not know what is called");
		}
	}

	[Test]
	public async Task CallsAreFollowed()
	{
		static void Divide(Assembler c)
		{
			c.idiv(r8d);
		}

		static Action<Assembler> Call(uint offset)
		{
			return c => c.call(SyntheticUnwindInformation.ImageBase + offset);
		}

		static void Throw(Assembler c)
		{
			c.call(ThrowHelper);
		}

		using (Assert.Multiple())
		{
			await Assert.That(IsSilent(Call(Second), Divide)).IsTrue();
			await Assert.That(IsSilent(Call(Second), Call(Third), Divide)).IsTrue();
			await Assert.That(IsSilent(Call(Second), Call(First), Divide)).IsFalse().Because("nobody divides in the circle");
			await Assert.That(IsSilent(c =>
			{
				Call(Second)(c);
				Call(Third)(c);
			}, Divide, Throw)).IsFalse().Because("the third one throws");
			await Assert.That(IsSilent(Call(Second), c =>
			{
				Call(First)(c);
				c.idiv(r8d);
			})).IsTrue().Because("one of the circle divides");
		}
	}

	[Test]
	public async Task ACodeThatCannotBeReadMayBeSilent()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsSilent(c => c.db((byte)0x06))).IsTrue();
			await Assert.That(IsSilent(c =>
			{
				c.call(ThrowHelper);
				c.db((byte)0x06);
			})).IsFalse().Because("what it throws is known before that");
		}
	}

	/// <summary>
	/// On Windows a function without unwind information is a leaf. If its code says otherwise, nothing is known about it.
	/// </summary>
	[Test]
	public async Task ACodeWhoseInformationIsMissingMayBeSilent()
	{
		using (Assert.Multiple())
		{
			await Assert.That(IsSilentWithoutInformation(c => c.add(eax, 5))).IsFalse();
			await Assert.That(IsSilentWithoutInformation(c =>
			{
				c.sub(rsp, 0x28);
				c.add(rsp, 0x28);
			})).IsTrue();
		}

		static bool IsSilentWithoutInformation(Action<Assembler> function)
		{
			return IsSilent(NativePlatform.Windows, new EmptyTable(), function);
		}
	}

	[Test]
	public async Task ACallOfASilentMethodMustBeTheOnlyEffect()
	{
		LifterHarness windows = new(NativePlatform.Windows);
		LifterHarness systemV = new(NativePlatform.SystemV);
		foreach (LifterHarness harness in new[] { windows, systemV })
		{
			// The called method divides by its second argument.
			ulong callee = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "GetHealth"))!.Value;
			harness.UnwindTable = new SingleFunctionTable(callee);
			harness.SetImageCode(callee, c =>
			{
				c.cdq();
				c.idiv(esi);
				c.ret();
			});
		}

		static void Assemble(LifterHarness harness, Assembler c, bool hasStore)
		{
			ulong callee = harness.Binary.GetAddress(harness.Game.FindMethod("Unit", "GetHealth"))!.Value;
			if (hasStore)
			{
				c.inc(__dword_ptr[harness.First + 0x34]);
			}
			c.jmp(callee);
		}

		using (Assert.Multiple())
		{
			await Assert.That(windows.FindReason("Unit", "GetHealth", c => Assemble(windows, c, false))).IsNull();
			await Assert.That(windows.FindReason("Unit", "GetHealth", c => Assemble(windows, c, true))).IsEqualTo(StubReason.UnprovenDivision);
			await Assert.That(systemV.FindReason("Unit", "GetHealth", c => Assemble(systemV, c, false))).IsEqualTo(StubReason.UnprovenDivision);
		}
	}

	/// <summary>
	/// Whether the first of some functions is silent. Each one ends with a return.
	/// </summary>
	private static bool IsSilent(params ReadOnlySpan<Action<Assembler>> functions)
	{
		return IsSilent(NativePlatform.SystemV, new FixedSizeTable(), functions);
	}

	private static bool IsSilent(NativePlatform platform, IUnwindTable table, params ReadOnlySpan<Action<Assembler>> functions)
	{
		SyntheticImage image = new(platform, SyntheticUnwindInformation.ImageBase);
		for (int i = 0; i < functions.Length; i++)
		{
			ulong address = SyntheticUnwindInformation.ImageBase + First + (ulong)i * FunctionSize;
			Assembler assembler = new(64);
			functions[i](assembler);
			assembler.ret();
			using MemoryStream stream = new();
			assembler.Assemble(new StreamCodeWriter(stream), address);
			byte[] bytes = new byte[FunctionSize];
			bytes.AsSpan().Fill(0x90);
			stream.ToArray().CopyTo(bytes, 0);
			image.Add(address, bytes, true);
		}
		SampleGame game = new();
		SilentDivisions divisions = new(image, table, new ThrowingHelper(), new NumberedMethods(game, functions.Length), EngineLimits.Default);
		return divisions.Contains(SyntheticUnwindInformation.ImageBase + First);
	}

	/// <summary>
	/// A table in which every function has the same size.
	/// </summary>
	private sealed class FixedSizeTable : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = new UnwindEntry([new CodeRange(address, FunctionSize)], false);
			return UnwindLookup.Found;
		}
	}

	/// <summary>
	/// A table without functions.
	/// </summary>
	private sealed class EmptyTable : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = null;
			return UnwindLookup.Missing;
		}
	}

	/// <summary>
	/// A table with one function that ends with its second return address.
	/// </summary>
	private sealed class SingleFunctionTable(ulong function) : IUnwindTable
	{
		public UnwindLookup Find(ulong address, out UnwindEntry? entry)
		{
			entry = address == function ? new UnwindEntry([new CodeRange(address, 4)], false) : null;
			return entry is null ? UnwindLookup.Missing : UnwindLookup.Found;
		}
	}

	/// <summary>
	/// A single helper that throws.
	/// </summary>
	private sealed class ThrowingHelper : IRuntimeHelpers
	{
		public ulong? StoreFunction => null;

		public RuntimeHelper? Find(ulong address)
		{
			return address == ThrowHelper ? new RuntimeHelper(address, HelperRole.ThrowNullReference, true) : null;
		}

		public IReadOnlyList<RuntimeHelper> GetAll(HelperRole role)
		{
			return [];
		}
	}

	/// <summary>
	/// Managed methods at the first few places.
	/// </summary>
	private sealed class NumberedMethods(SampleGame game, int count) : IGameMethods
	{
		public ulong? GetAddress(ManagedMethod method)
		{
			return null;
		}

		public ImmutableArray<ManagedMethod> GetOwners(ulong address)
		{
			ulong start = SyntheticUnwindInformation.ImageBase + First;
			return address >= start && address < start + (ulong)count * FunctionSize && (address - start) % FunctionSize == 0 ? [game.ObjectConstructor] : [];
		}

		public GenericInstances? FindInstances(ManagedMethod method)
		{
			return null;
		}

		public ManagedMethod? FindVirtualMethod(ManagedType type, int slot)
		{
			return null;
		}

		public ManagedMethod? FindInterfaceMethod(ManagedType interfaceType, int slot)
		{
			return null;
		}
	}
}
