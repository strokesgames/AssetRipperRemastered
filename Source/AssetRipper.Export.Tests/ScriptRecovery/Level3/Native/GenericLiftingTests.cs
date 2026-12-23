using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// Shared generic code finds its types and methods through its own <c>MethodInfo</c>.
/// </summary>
internal class GenericLiftingTests
{
	private const int MethodClass = 32;
	private const int MethodContext = 56;
	private const int ClassContext = 192;
	private const int ClassFlags = 309;
	private readonly LifterHarness harness = new(NativePlatform.Windows);
	private readonly ManagedMethod get;

	private SampleGame Game => harness.Game;

	private TermFactory Terms => harness.Terms;

	public GenericLiftingTests()
	{
		TypeDefinition box = Game.FindType("Box`1").Definition!;
		ManagedType owner = Game.Model.GetInstance(box, [Game.Model.GetSharedReference(box.GenericParameters[0])]);
		get = Game.Model.GetManagedMethod(owner, box.Methods.Single(m => m.Name == "Get"), []);
	}

	/// <summary>
	/// The code gets a class from the table of its own class and creates an object of it.
	/// </summary>
	[Test]
	public async Task ATypeComesFromTheContextOfTheClass()
	{
		harness.Contexts.Set(get.Owner, MetadataSlot.ForClass(Game.Registry), MetadataSlot.ForClass(Game.Unit));

		LiftedMethod lifted = Lift(c => LoadFromClass(c, 1));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Single().Kind).IsEqualTo(EffectKind.Allocate);
			await Assert.That(lifted.Blocks[0].Effects.Single().Type).IsSameReferenceAs(Game.Unit);
			await Assert.That(FindReason(c => LoadFromClass(c, 2))).IsEqualTo(StubReason.UnresolvedMetadata).Because("the table has only two entries");
		}

		void LoadFromClass(Assembler c, int index)
		{
			c.mov(rax, __[rdx + MethodClass]);
			c.mov(rax, __[rax + ClassContext]);
			c.mov(rcx, __[rax + index * 8]);
		}
	}

	/// <summary>
	/// The runtime looks up the method that a value type has for a constrained call. The code only passes it on.
	/// </summary>
	[Test]
	public async Task TheMethodOfAConstrainedCallIsOnlyPassedOn()
	{
		harness.Contexts.Set(get.Owner, null, MetadataSlot.ForClass(Game.Unit));

		using (Assert.Multiple())
		{
			await Assert.That(Lift(c => Load(c, r9)).Blocks[0].Effects.Single().Type).IsSameReferenceAs(Game.Unit);
			await Assert.That(FindReason(c => Load(c, rcx))).IsNotNull().Because("it is no class");
			await Assert.That(FindReason(c =>
			{
				Load(c, r9);
				c.mov(rax, __[r9]);
			})).IsNotNull().Because("nothing says which method it is");
		}

		void Load(Assembler c, AssemblerRegister64 register)
		{
			c.mov(rax, __[rdx + MethodClass]);
			c.mov(rax, __[rax + ClassContext]);
			c.mov(rcx, __[rax + 8]);
			c.mov(register, __[rax]);
		}
	}

	/// <summary>
	/// The class can need work of the runtime before anything looks into it, of which the method shows nothing.
	/// </summary>
	[Test]
	public async Task AClassIsPreparedWithoutATrace()
	{
		harness.Contexts.Set(get.Owner, MetadataSlot.ForClass(Game.Unit), MetadataSlot.ForClass(Game.Registry));

		using (Assert.Multiple())
		{
			await Assert.That(Lift(c => Load(c, HelperRole.PrepareClass, 0)).Blocks[0].Effects.Single().Type).IsSameReferenceAs(Game.Unit);
			await Assert.That(Lift(c => Load(c, HelperRole.SetUpClass, 0)).Blocks[0].Effects.Single().Type).IsSameReferenceAs(Game.Unit);
			await Assert.That(FindReason(c => Load(c, HelperRole.PrepareClass, 1))).IsEqualTo(StubReason.ControlFlow).Because("it prepares another class");
			await Assert.That(FindReason(c => Load(c, HelperRole.SetUpClass, 1))).IsEqualTo(StubReason.ControlFlow).Because("it prepares another class");
			await Assert.That(FindReason(c => Load(c, HelperRole.InitializeClass, 0))).IsEqualTo(StubReason.ControlFlow).Because("that would run a static constructor");
		}

		void Load(Assembler c, HelperRole role, int prepared)
		{
			Label isReady = c.CreateLabel();
			c.mov(rax, __[rdx + MethodClass]);
			c.mov(rbx, __[rax + ClassContext]);
			c.mov(rcx, __[rbx]);
			c.test(__byte_ptr[rcx + ClassFlags], 1);
			c.jne(isReady);
			c.mov(rcx, __[rbx + prepared * 8]);
			c.call(harness.Binary.GetHelper(role));
			c.mov(rcx, __[rbx]);
			c.Label(ref isReady);
		}
	}

	/// <summary>
	/// A method that needs its own context loads its metadata slots before the runtime makes the context.
	/// </summary>
	[Test]
	public async Task TheContextOfTheMethodIsMadeTheFirstTime()
	{
		harness.Contexts.Set(get, MetadataSlot.ForClass(Game.Unit));

		using (Assert.Multiple())
		{
			LiftedBlock block = Lift(c => Prepare(c, () => { }, true)).Blocks[0];
			await Assert.That(block.Effects.Single().Type).IsSameReferenceAs(Game.Unit);
			await Assert.That(FindReason(c => Prepare(c, () => c.mov(__dword_ptr[rsi + 0x10], 1), true))).IsEqualTo(StubReason.ControlFlow).Because("it stores to a field");
			await Assert.That(FindReason(c => Prepare(c, () => c.call(harness.Binary.GetAddress(Game.FindMethod("Unit", "Enlist"))!.Value), true))).IsEqualTo(StubReason.ControlFlow).Because("it calls a method");
			await Assert.That(FindReason(c => Prepare(c, () => { }, false))).IsEqualTo(StubReason.ControlFlow).Because("nobody makes the context");
		}

		void Prepare(Assembler c, Action more, bool isMade)
		{
			Label isReady = c.CreateLabel();
			c.mov(rbx, rdx);
			c.mov(rsi, rcx);
			c.cmp(__qword_ptr[rdx + MethodContext], 0);
			c.jne(isReady);
			c.AddInstruction(Instruction.Create(Code.Lea_r64_m, rcx, LifterHarness.Global(harness.Binary.GetSlot("unit"))));
			c.call(harness.Binary.GetHelper(HelperRole.InitializeMetadata));
			more();
			c.cmp(__qword_ptr[rbx + MethodContext], 0);
			c.jne(isReady);
			if (isMade)
			{
				c.mov(rcx, rbx);
				c.call(harness.Binary.GetHelper(HelperRole.PrepareMethod));
			}
			c.Label(ref isReady);
			c.mov(rax, __[rbx + MethodContext]);
			c.mov(rcx, __[rax]);
		}
	}

	[Test]
	public async Task OrdinaryCodeHasNoContext()
	{
		await Assert.That(harness.FindReason("Unit", "Enlist", c =>
		{
			c.mov(rax, __[rdx + MethodClass]);
			c.mov(rax, __[rax + ClassContext]);
			c.ret();
		})).IsNotNull();
	}

	private StubReason? FindReason(Action<Assembler> load)
	{
		return harness.FindReason(get, Write(load));
	}

	private LiftedMethod Lift(Action<Assembler> load)
	{
		return harness.Lift(get, Write(load));
	}

	/// <summary>
	/// Code that creates an object of a class and returns it.
	/// </summary>
	/// <param name="load">Puts the class into the first register.</param>
	private Action<Assembler> Write(Action<Assembler> load)
	{
		return c =>
		{
			c.push(rbx);
			c.push(rsi);
			c.sub(rsp, 0x28);
			load(c);
			c.call(harness.Binary.GetHelper(HelperRole.AllocateObject));
			c.xor(eax, eax);
			c.add(rsp, 0x28);
			c.pop(rsi);
			c.pop(rbx);
			c.ret();
		};
	}
}
