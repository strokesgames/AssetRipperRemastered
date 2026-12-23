using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using Iced.Intel;
using System.Collections.Immutable;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

/// <summary>
/// Checks the hand-written samples themselves, so that a part of the engine is not measured against a mistake.
/// </summary>
internal class SampleMethodsTests
{
	private readonly SampleGame game = new();

	[Test]
	public async Task EverySampleIsWellFormed()
	{
		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				LiftedMethod lifted = sample.Lift(new TermFactory(EngineLimits.Default));
				GeneratedBody body = sample.Generate();
				// The stack is only known in a method, because "ret" takes a value from it or not.
				sample.Method.Definition.CilMethodBody = body.Body;
				body.Body.Instructions.CalculateOffsets();

				await Assert.That(LiftedMethodValidator.FindProblem(lifted)).IsNull().Because(sample.ToString());
				await Assert.That(() => body.Body.VerifyLabels()).ThrowsNothing();
				await Assert.That(body.Body.ComputeMaxStack()).IsLessThanOrEqualTo(3).Because(sample.ToString());
				await Assert.That(body.Witness.CutPoints.Length).IsEqualTo(lifted.Blocks.Length);
			}
		}
	}

	[Test]
	[Arguments(NativePlatform.Windows)]
	[Arguments(NativePlatform.SystemV)]
	public async Task EverySampleHasCode(NativePlatform platform)
	{
		SampleBinary binary = new(game, platform);

		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				MethodCode code = binary.Read(binary.GetAddress(sample.Method)!.Value);
				List<Instruction> instructions = Decode(code);

				await Assert.That(instructions.Any(i => i.IsInvalid)).IsFalse().Because(sample.ToString());
				await Assert.That(instructions[^1].FlowControl is FlowControl.Return or FlowControl.UnconditionalBranch or FlowControl.Interrupt).IsTrue().Because(sample.ToString());
				foreach (Instruction call in instructions.Where(i => i.FlowControl is FlowControl.Call || i.Mnemonic is Mnemonic.Jmp))
				{
					bool isKnown = !binary.GetOwners(call.NearBranchTarget).IsEmpty || ((IRuntimeHelpers)binary).Find(call.NearBranchTarget) is not null;
					await Assert.That(isKnown).IsTrue().Because($"{sample} calls {call.NearBranchTarget:x}");
				}
			}
		}
	}

	[Test]
	public async Task OffsetsInTheCodeAreThoseOfTheLayout()
	{
		SampleTypeLayout layout = new(game.Model);

		using (Assert.Multiple())
		{
			await Assert.That(OffsetOf(layout, "health")).IsEqualTo(0x10);
			await Assert.That(OffsetOf(layout, "alive")).IsEqualTo(0x14);
			await Assert.That(OffsetOf(layout, "level")).IsEqualTo(0x16);
			await Assert.That(OffsetOf(layout, "speed")).IsEqualTo(0x18);
			await Assert.That(OffsetOf(layout, "name")).IsEqualTo(0x20);
			await Assert.That(OffsetOf(layout, "target")).IsEqualTo(0x28);
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 0x30, 8)!.Value.Length).IsEqualTo(2).Because("position has two leaves");
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 0x34, 4)!.Value[0].Path.Select(f => f.Name)).IsEquivalentTo(["position", "Y"]);
			await Assert.That(layout.FindStaticLeaves(game.Registry, 0, 8)!.Value[0].Path[0].Name).IsEqualTo("current");
			await Assert.That(layout.GetSize(game.Point)).IsEqualTo(8);
			await Assert.That(layout.FindInstanceLeaves(game.Unit, 0x100, 4)).IsNull();
			await Assert.That(layout.GetLeaves(game.FindType("Overlay"))).IsNull();
		}
	}

	[Test]
	public async Task ArgumentsAreWhereThePlatformPutsThem()
	{
		ManagedMethod method = game.FindMethod("Unit", "SetHealth");
		MethodPlacement windows = new SampleCallingConvention(NativePlatform.Windows).GetPlacement(method);
		MethodPlacement systemV = new SampleCallingConvention(NativePlatform.SystemV).GetPlacement(method);

		using (Assert.Multiple())
		{
			await Assert.That(Registers(windows)).IsEquivalentTo((NativeRegister[])[Register.RCX, Register.RDX]);
			await Assert.That(windows.MethodInfo.Register).IsEqualTo(Register.R8);
			await Assert.That(Registers(systemV)).IsEquivalentTo((NativeRegister[])[Register.RDI, Register.RSI]);
			await Assert.That(systemV.MethodInfo.Register).IsEqualTo(Register.RDX);
			await Assert.That(new SampleCallingConvention(NativePlatform.SystemV).IsPreserved(Register.RDI)).IsFalse();
			await Assert.That(new SampleCallingConvention(NativePlatform.SystemV).IsPreserved(Register.XMM6)).IsFalse();
			await Assert.That(new SampleCallingConvention(NativePlatform.Windows).IsPreserved(Register.RDI)).IsTrue();
		}
	}

	private int OffsetOf(SampleTypeLayout layout, string field)
	{
		for (int offset = 0x10; offset < 0x40; offset++)
		{
			if (layout.FindInstanceLeaves(game.Unit, offset, 1) is { } leaves && leaves[0].Path[0].Name == field)
			{
				return offset;
			}
		}
		return -1;
	}

	private static ImmutableArray<NativeRegister> Registers(MethodPlacement placement)
	{
		return [.. placement.Arguments.Select(a => a.Pieces[0].Location.Register)];
	}

	private static List<Instruction> Decode(MethodCode code)
	{
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader([.. code.Bytes[0]]), code.Address);
		List<Instruction> instructions = [];
		while (decoder.IP < code.Ranges[0].End)
		{
			instructions.Add(decoder.Decode());
		}
		return instructions;
	}
}
