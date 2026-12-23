using AsmResolver.DotNet;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Engine;

internal class EntryFactsTests
{
	private readonly SampleGame game = new();
	private readonly TermFactory terms = new(EngineLimits.Default);

	[Test]
	public async Task OnlyThisOfAClassIsNotNull()
	{
		using (Assert.Multiple())
		{
			await Assert.That(EntryFacts.GetNonNull(game.FindMethod("Unit", "Attack"), terms).SequenceEqual([terms.Argument(0, game.Unit)])).IsTrue();
			await Assert.That(EntryFacts.GetNonNull(game.FindMethod("Point", "GetX"), terms).IsEmpty).IsTrue();
			await Assert.That(EntryFacts.GetNonNull(game.FindMethod("Registry", "Register"), terms).IsEmpty).IsTrue();
		}
	}

	[Test]
	public async Task CallingAStaticMethodRunsTheStaticConstructorBeforehand()
	{
		using (Assert.Multiple())
		{
			await Assert.That(EntryFacts.GetInitializedClasses(game.FindMethod("Registry", "Register")).SequenceEqual([game.Registry])).IsTrue();
			await Assert.That(EntryFacts.GetInitializedClasses(game.FindMethod("Unit", "GetCount")).IsEmpty).IsTrue().Because("Unit has no static constructor");
		}
	}

	[Test]
	public async Task ATypeMarkedBeforeFieldInitIsNotInitializedByACall()
	{
		// C# marks a class like that if it has static field initializers but no static constructor of its own.
		game.Registry.Definition!.IsBeforeFieldInit = true;

		await Assert.That(EntryFacts.GetInitializedClasses(game.FindMethod("Registry", "Register")).IsEmpty).IsTrue();
	}

	/// <summary>
	/// Whoever has an object of a class has already caused the static constructor to run.
	/// </summary>
	[Test]
	public async Task TheClassOfAConstructorIsAlwaysInitialized()
	{
		SampleGame other = new();
		other.Unit.Definition!.IsBeforeFieldInit = true;
		bool before = EntryFacts.GetInitializedClasses(other.FindMethod("Unit", ".ctor")).IsEmpty;
		TypeDefinition unit = game.Unit.Definition!;
		unit.IsBeforeFieldInit = true;
		unit.GetOrCreateStaticConstructor();

		using (Assert.Multiple())
		{
			await Assert.That(before).IsTrue().Because("there is no static constructor");
			await Assert.That(EntryFacts.GetInitializedClasses(game.FindMethod("Unit", ".ctor")).SequenceEqual([game.Unit])).IsTrue();
			await Assert.That(EntryFacts.GetInitializedClasses(game.FindMethod("Unit", "GetHealth")).IsEmpty).IsTrue().Because("the generated code checks again");
		}
	}
}
