using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Terms;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using static Iced.Intel.AssemblerRegisters;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native;

/// <summary>
/// How by-reference values become the locations they lead to.
/// </summary>
internal class ByReferenceLiftingTests
{
	private readonly LifterHarness harness = new(NativePlatform.Windows);

	private TermFactory Terms => harness.Terms;

	private SampleGame Game => harness.Game;

	private ManagedType PointReference => Game.Model.GetByReferenceType(Game.Point);

	private ManagedType NumberReference => Game.Model.GetByReferenceType(Game.Int32);

	private ManagedField Y => Game.FindField("Point", "Y");

	[Test]
	public async Task AMethodOfAStructureReadsItsFields()
	{
		LiftedMethod lifted = harness.Lift("Point", "GetX", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 4]);
			c.ret();
		});
		Term self = Terms.Argument(0, PointReference);

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.IsEmpty).IsTrue().Because("nothing checks the address for null");
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Load(Terms.FieldAddress(self, Y)));
		}
	}

	[Test]
	public async Task AByReferenceToANumberIsTheLocationItself()
	{
		LiftedMethod lifted = harness.Lift("Unit", "AddTo", c =>
		{
			c.mov(eax, __dword_ptr[rcx + 0x10]);
			c.add(__dword_ptr[rdx], eax);
			c.ret();
		});
		Term total = Terms.Argument(1, NumberReference);
		Term health = Load(Terms.FieldAddress(Terms.Argument(0, Game.Unit), Game.FindField("Unit", "health")));

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Effects.Length).IsEqualTo(1);
			await Assert.That(lifted.Blocks[0].Effects[0].Arguments.SequenceEqual([total, Terms.Add(Load(total), health)])).IsTrue();
		}
	}

	[Test]
	public async Task NothingIsKnownAroundTheLocation()
	{
		using (Assert.Multiple())
		{
			await Assert.That(harness.FindReason("Unit", "AddTo", c =>
			{
				c.mov(__dword_ptr[rdx + 4], 1);
				c.ret();
			})).IsEqualTo(StubReason.UnknownField);
			await Assert.That(harness.FindReason("Unit", "AddTo", c =>
			{
				c.mov(__qword_ptr[rdx], 1);
				c.ret();
			})).IsEqualTo(StubReason.UnknownField).Because("the store is wider than the location");
			await Assert.That(harness.FindReason("Unit", "AddTo", c =>
			{
				c.mov(__byte_ptr[rdx + 1], 1);
				c.ret();
			})).IsEqualTo(StubReason.PartialFieldStore);
			await Assert.That(harness.FindReason("Point", "GetX", c =>
			{
				c.mov(eax, __dword_ptr[rcx - 4]);
				c.ret();
			})).IsEqualTo(StubReason.UnknownField);
			await Assert.That(harness.FindReason("Point", "GetX", c =>
			{
				c.mov(eax, __dword_ptr[rcx + 8]);
				c.ret();
			})).IsEqualTo(StubReason.UnknownField);
		}
	}

	[Test]
	public async Task AWideStoreFillsAStructure()
	{
		LiftedMethod lifted = harness.Lift("Point", "GetX", c =>
		{
			c.xor(eax, eax);
			c.mov(__qword_ptr[rcx], rax);
			c.ret();
		});
		Term self = Terms.Argument(0, PointReference);
		Term[] addresses = [.. lifted.Blocks[0].Effects.Select(e => e.Arguments[0])];

		await Assert.That(addresses.SequenceEqual([Terms.FieldAddress(self, Game.FindField("Point", "X")), Terms.FieldAddress(self, Y)])).IsTrue();
	}

	[Test]
	public async Task TheTypeSaysWhatAnAddressMeans()
	{
		AddressResolver addresses = CreateResolver();
		Term unit = Terms.Argument(0, Game.Unit);
		Term position = Terms.FieldAddress(unit, Game.FindField("Unit", "position"));
		ManagedField x = Game.FindField("Point", "X");
		int offset = FindOffset("position");
		Term address = Terms.Add(unit, Terms.Constant((UInt128)offset, 64));
		Term self = Terms.Argument(1, PointReference);

		using (Assert.Multiple())
		{
			await Assert.That(addresses.Find(address, Game.Point)).IsSameReferenceAs(position);
			await Assert.That(addresses.Find(address, Game.Int32)).IsSameReferenceAs(Terms.FieldAddress(position, x));
			await Assert.That(addresses.Find(Terms.Add(address, Terms.Constant(4, 64)), Game.Int32)).IsSameReferenceAs(Terms.FieldAddress(position, Y));
			await Assert.That(addresses.Find(self, Game.Point)).IsSameReferenceAs(self);
			await Assert.That(addresses.Find(self, Game.Int32)).IsSameReferenceAs(Terms.FieldAddress(self, x));
			await Assert.That(addresses.Find(self, Game.Single)).IsNull().Because("there is another type");
			await Assert.That(addresses.Find(unit, Game.Int32)).IsNull().Because("the start of an object is no field");
			await Assert.That(addresses.Find(Terms.StackPointer(), Game.Int32)).IsSameReferenceAs(Terms.StackPointer());
		}
	}

	[Test]
	public async Task AnElementOfAnArrayIsALocation()
	{
		AddressResolver addresses = CreateResolver();
		Term points = Terms.Argument(1, Game.Model.GetArrayType(Game.Point));
		Term index = Terms.Argument(2, Game.Int32);
		Term offset = Terms.Multiply(Terms.SignExtend(index, 64), Terms.Constant(8, 64));
		Term address = Terms.Add(Terms.Add(points, offset), Terms.Constant(0x20, 64));
		Term element = Terms.ElementAddress(points, index, Game.Point);

		using (Assert.Multiple())
		{
			await Assert.That(addresses.Find(address, Game.Point)).IsSameReferenceAs(element);
			await Assert.That(addresses.Find(Terms.Add(address, Terms.Constant(4, 64)), Game.Int32)).IsSameReferenceAs(Terms.FieldAddress(element, Y));
			await Assert.That(addresses.Find(Terms.Add(points, Terms.Constant(0x28, 64)), Game.Point)).IsSameReferenceAs(Terms.ElementAddress(points, Terms.Int32(1), Game.Point));
			await Assert.That(addresses.Find(address, Game.Single)).IsNull().Because("there is another type");
			await Assert.That(() => addresses.Find(Terms.Add(address, Terms.Constant(4, 64)), Game.Point)).Throws<StubException>().Because("the location would reach into the next element");
		}
	}

	[Test]
	public async Task UnknownPlacesAreRefused()
	{
		AddressResolver addresses = CreateResolver();
		Term unit = Terms.Argument(0, Game.Unit);
		Term overlay = Terms.Argument(1, Game.Model.GetByReferenceType(Game.FindType("Overlay")));

		using (Assert.Multiple())
		{
			await Assert.That(FindReason(Terms.Add(unit, Terms.Constant(0x400, 64)), Game.Int32)).IsEqualTo(StubReason.UnknownField).Because("a derived class can have fields there");
			await Assert.That(FindReason(overlay, Game.Int32)).IsEqualTo(StubReason.UnknownTypeLayout);
			await Assert.That(FindReason(Terms.Add(unit, Terms.Unknown(64)), Game.Int32)).IsEqualTo(StubReason.UntypedMemory);
		}

		StubReason? FindReason(Term address, ManagedType element)
		{
			try
			{
				addresses.Find(address, element);
				return null;
			}
			catch (StubException exception)
			{
				return exception.Reason;
			}
		}
	}

	[Test]
	public async Task AFieldCanBeReturnedByReference()
	{
		MethodDefinition method = new("GetHealthReference", MethodAttributes.Public | MethodAttributes.HideBySig, MethodSignature.CreateInstance(NumberReference.Signature));
		Game.Unit.Definition!.Methods.Add(method);
		LiftedMethod lifted = harness.Lift("Unit", "GetHealthReference", c =>
		{
			c.lea(rax, __[rcx + 0x10]);
			c.ret();
		});

		using (Assert.Multiple())
		{
			await Assert.That(lifted.Blocks[0].Exit.Value).IsSameReferenceAs(Terms.FieldAddress(Terms.Argument(0, Game.Unit), Game.FindField("Unit", "health")));
			await Assert.That(harness.FindReason("Unit", "GetHealthReference", c =>
			{
				c.lea(rax, __[rcx + 0x18]);
				c.ret();
			})).IsEqualTo(StubReason.UntypedMemory).Because("speed is a float");
			await Assert.That(harness.FindReason("Unit", "GetHealthReference", c =>
			{
				c.xor(eax, eax);
				c.ret();
			})).IsEqualTo(StubReason.ByReference);
		}
	}

	private int FindOffset(string field)
	{
		SampleTypeLayout layout = new(Game.Model);
		for (int offset = 16; ; offset += 4)
		{
			if (layout.FindInstanceLeaves(Game.Unit, offset, 4) is [{ } leaf] && leaf.Path[0].Name == field)
			{
				return offset;
			}
		}
	}

	private Term Load(Term address)
	{
		return new EffectRecorder(Terms, 0, [], []).Load(address, Game.Int32);
	}

	private AddressResolver CreateResolver()
	{
		EffectRecorder recorder = new(Terms, 0, [], []);
		return new AddressResolver(harness.Services, Terms, recorder, new KnownTypes(Game.Model, recorder));
	}
}
