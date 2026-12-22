using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class NumberMethodsTests
{
	private readonly SampleGame game = new();
	private readonly ModuleDefinition engine;

	public NumberMethodsTests()
	{
		engine = game.AddNumberMethods();
	}

	[Test]
	public async Task TheMethodsOfUnityAndTheCoreLibraryAreFunctions()
	{
		using (Assert.Multiple())
		{
			await Assert.That(Find(engine, "Mathf", "Ceil", 1)).IsEqualTo(NumberFunction.Ceiling);
			await Assert.That(Find(engine, "Mathf", "Pow", 2)).IsEqualTo(NumberFunction.Power);
			await Assert.That(Find(Core, "Math", "Round", 1)).IsEqualTo(NumberFunction.RoundToEven);
			await Assert.That(Find(Core, "Math", "Log", 1)).IsEqualTo(NumberFunction.Logarithm);
			await Assert.That(Find(Core, "Math", "Log", 2)).IsNull().Because("the logarithm for another base is an ordinary method");
			await Assert.That(Find(engine, "Mathf", "Sign", 1)).IsNull();
			await Assert.That(Core.TopLevelTypes.Single(t => t.Name == "Math").Methods.Where(m => m.Name == "Abs").Select(m => NumberMethods.Find(game.Model.GetManagedMethod(m))))
				.IsEquivalentTo(new NumberFunction?[] { NumberFunction.Absolute, NumberFunction.Absolute, null }).Because("the absolute value of an integer can overflow");
		}
	}

	[Test]
	public async Task ATypeOfTheGameWithTheSameNameIsNotMeant()
	{
		ManagedMethod sine = game.Model.GetManagedMethod(engine.TopLevelTypes.Single(t => t.Name == "Mathf").Methods.Single(m => m.Name == "Sin"));
		await Assert.That(NumberMethods.Find(sine)).IsEqualTo(NumberFunction.Sine);

		engine.Assembly!.Name = "GameEngine";

		await Assert.That(NumberMethods.Find(sine)).IsNull();
	}

	[Test]
	public async Task TheMethodOfUnityComesFirst()
	{
		using (Assert.Multiple())
		{
			await Assert.That(game.Model.NumberMethods.FindAll(NumberFunction.Absolute, 32).Select(m => m.Owner.Definition!.Name!.Value)).IsEquivalentTo(["Mathf", "Math"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
			await Assert.That(game.Model.NumberMethods.FindAll(NumberFunction.Absolute, 64).Select(m => m.ReturnType.Width)).IsEquivalentTo([64]);
			await Assert.That(game.Model.NumberMethods.FindAll(NumberFunction.Sine, 32)).HasSingleItem();
			await Assert.That(game.Model.NumberMethods.FindAll(NumberFunction.Tangent, 64)).IsEmpty();
		}
	}

	[Test]
	[Arguments("sinf", NumberFunction.Sine, 32)]
	[Arguments("sin", NumberFunction.Sine, 64)]
	[Arguments("atan2f", NumberFunction.ArcTangentOfPoint, 32)]
	[Arguments("fmodf", NumberFunction.Remainder, 32)]
	[Arguments("ceil", NumberFunction.Ceiling, 64)]
	public async Task FunctionsOfTheCLibraryHaveTheirWidthInTheirName(string name, NumberFunction function, int width)
	{
		await Assert.That(NativeNumberFunction.Find(name)).IsEqualTo(new NativeNumberFunction(function, width));
	}

	[Test]
	[Arguments("modf")]
	[Arguments("f")]
	[Arguments("sinff")]
	[Arguments("sincosf")]
	[Arguments("round")]
	public async Task OtherFunctionsAreNotKnown(string name)
	{
		await Assert.That(NativeNumberFunction.Find(name)).IsNull();
	}

	private ModuleDefinition Core => game.ObjectConstructor.Definition.DeclaringModule!;

	private NumberFunction? Find(ModuleDefinition module, string type, string name, int parameterCount)
	{
		return NumberMethods.Find(game.Model.GetManagedMethod(module.TopLevelTypes.Single(t => t.Name == type).Methods.Single(m => m.Name == name && m.Parameters.Count == parameterCount)));
	}
}
