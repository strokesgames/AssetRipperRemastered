using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Generates every sample method and looks at the IL and at the source code that comes out.
/// </summary>
internal class SampleGenerationTests
{
	private readonly SampleGame game = new();

	[Test]
	public async Task EverySampleGetsTheExpectedInstructions()
	{
		using (Assert.Multiple())
		{
			foreach (SampleMethod sample in SampleMethods.GetAll(game))
			{
				GeneratedBody actual = Generate(sample.Lift(new TermFactory(EngineLimits.Default)));
				GeneratedBody expected = sample.Generate();

				await Assert.That(Describe(actual)).IsEqualTo(Describe(expected)).Because(sample.ToString());
				await Assert.That(actual.Body.LocalVariables.Count).IsEqualTo(0).Because(sample.ToString());
				await Assert.That(actual.Witness.EmptyCalls.SequenceEqual(expected.Witness.EmptyCalls)).IsTrue().Because(sample.ToString());
			}
		}
	}

	[Test]
	public async Task EverySampleCompilesToWhatItWasBefore()
	{
		foreach (SampleMethod sample in SampleMethods.GetAll(game))
		{
			Attach(sample.Method, Generate(sample.Lift(new TermFactory(EngineLimits.Default))));
		}
		MissingBodies.Add(game);

		SourcePrinter printer = new(game.Scripts, game.ObjectConstructor.Definition.DeclaringModule!);
		string unit = printer.Print("Assembly-CSharp", "Unit");
		string registry = printer.Print("Assembly-CSharp", "Registry");

		TestContext.Current?.Output.WriteLine(unit + registry);
		using (Assert.Multiple())
		{
			await Assert.That(printer.Errors).IsEmpty();
			await Assert.That(unit).Contains("return health;");
		}
	}

	internal GeneratedBody Generate(LiftedMethod lifted)
	{
		AccessRules access = new(game.Model);
		FixedSummaries summaries = new(game.ObjectConstructor, game.FindMethod("Entity", ".ctor"));
		return new BodyGenerator(new BodyPlanner(game.Model, access, summaries), new IlWriter(game.Model, access)).Generate(lifted);
	}

	private static void Attach(ManagedMethod method, GeneratedBody body)
	{
		new GeneratedBodyImporter().Attach(method.Definition, body);
	}

	private static string Describe(GeneratedBody body)
	{
		return string.Join("; ", body.Body.Instructions.Select(i => i.Operand is null ? i.OpCode.Mnemonic : $"{i.OpCode.Mnemonic} {i.Operand}"));
	}
}
