using AsmResolver.DotNet;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that the code of a generic type still finds the field of a property that is gone (CS1061).
/// </summary>
internal class BackingFieldNameTests
{
	private const string Scripts = "Assembly-CSharp";

	[Test]
	public async Task CodeOfAGenericTypeFollowsTheNewNameOfTheField()
	{
		FaultyGame game = await FaultyGame.Create(RemoveProperty, (Scripts, """
			namespace Game
			{
				public class Box<T>
				{
					public T Content { get; set; }
					public T Swap(Box<T> other) { T old = Content; Content = other.Content; return old; }
				}
			}
			"""));

		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("Box")).Contains("private T Content;").And.Contains("return Content;");
		}
	}

	/// <summary>
	/// The linker removes a property that nothing looks for, but not its methods.
	/// </summary>
	private static void RemoveProperty(LoadedGame game)
	{
		game.RenameMethods("get_Content", "Read");
		game.RenameMethods("set_Content", "Write");
		TypeDefinition box = game.GetType("Game.Box`1");
		PropertyDefinition property = box.Properties.Single();
		property.SetSemanticMethods(null, null);
		box.Properties.Remove(property);
		foreach (MethodDefinition method in box.Methods.Where(m => !m.IsConstructor))
		{
			method.IsSpecialName = false;
		}
	}
}
