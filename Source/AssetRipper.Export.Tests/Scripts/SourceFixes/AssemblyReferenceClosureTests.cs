namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that an assembly definition also names the assemblies behind the used ones (CS0012).
/// </summary>
internal class AssemblyReferenceClosureTests
{
	private const string Base = "Game.Base";
	private const string Middle = "Game.Middle";
	private const string Top = "Game.Top";
	private const string Scripts = "Assembly-CSharp";

	/// <summary>
	/// The code of the last assembly does not use the first one, but the compiler has to look at both methods to choose one.
	/// </summary>
	private static readonly (string, string)[] Sources =
	[
		(Base, "namespace Game { public class Item { public int Weight; } }"),
		(Middle, "namespace Game { public class Tool : Item { public void Use(Item other) { } public void Use(int times) { } } }"),
		(Scripts, "namespace Game { public class Player { public Tool Hand; } }"),
		(Top, "namespace Game { public class Smith { public void Work(Tool tool) { tool.Use(3); } } }"),
	];

	[Test]
	public async Task DefinitionNamesTheAssemblyOfTheBaseType()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, Sources);

		ExportedGame export = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(export.Errors).IsEmpty();
			await Assert.That(export.References[Top]).IsEquivalentTo([Middle, Base]);
			await Assert.That(export.References[Middle]).IsEquivalentTo([Base]);
			await Assert.That(export.References[Base]).IsEmpty();
		}
	}

	/// <summary>
	/// Unity does not let a definition name the assembly that all loose scripts get into.
	/// </summary>
	[Test]
	public async Task DefinitionDoesNotNameTheAssemblyOfTheLooseScripts()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Scripts, "namespace Game { public class Item { } }"), (Middle, "namespace Game { public class Tool : Item { } }"), (Top, "namespace Game { public class Smith { public Tool Hand; } }"));

		ExportedGame export = await game.Export();

		await Assert.That(export.References[Top]).Contains(Middle).And.DoesNotContain(Scripts);
	}

	[Test]
	public async Task WithoutTheAssemblyOfTheBaseTypeTheCompilerGivesUp()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, Sources);

		ExportedGame export = await game.Export(hiddenReference: (Top, Base));

		await Assert.That(export.ErrorCodes).Contains("CS0012");
	}
}
